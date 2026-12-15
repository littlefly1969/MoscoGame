using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MoscoGame.Plus;

internal sealed class PersonalPlans(PlanVault vault, OpenAiPlan plan)
{
    internal sealed record Status(bool Pending,bool NeedsLogin,bool Online,string Model);
    private sealed record Ticket(string Binding,string Name,DateTimeOffset Until,OpenAiPlan.Challenge? Login=null);
    private sealed class Owner
    {
        internal readonly SemaphoreSlim Exclusive=new(1,1);
        internal CancellationTokenSource? Active;
    }
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    private readonly Lock gate=new();
    private readonly Dictionary<string,Ticket> tickets=[];
    private readonly Dictionary<string,Owner> owners=[];
    private static PlanError Expired()=>new(401,"Codice scaduto o già utilizzato. Richiedine uno nuovo in regia.");
    private static PlanError Busy()=>new(409,"È già in corso un’operazione sul tuo profilo.");
    private static PlanError LoginNeeded()=>new(503,"Autorizza di nuovo il piano ChatGPT dalla regia.");
    private static string Digest(string token)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    private Owner Account(string binding)
    {
        if (binding is not {Length:64} || !binding.All(char.IsAsciiHexDigit))
            throw new PlanError(400,"Collegamento non valido.");
        lock (gate)
        {
            if (!owners.TryGetValue(binding,out var owner)) owners[binding]=owner=new Owner();
            return owner;
        }
    }

    internal Status GetStatus(string binding)
    {
        lock (gate)
        {
            var saved=vault.Find(binding);
            var online=saved is {NeedsLogin:false};
            // Finish consumes the ticket before contacting OpenAI. Keep polling while it runs,
            // but never leave a failed or expired first registration pending forever.
            var pending=!online && ((owners.TryGetValue(binding,out var owner) && owner.Active!=null) ||
                tickets.Values.Any(t=>t.Binding==binding && t.Until>DateTimeOffset.UtcNow));
            return new(pending,!online && !pending,online,saved?.Model??"");
        }
    }

    private void RemoveTickets(string binding)
    {
        foreach (var key in tickets.Where(t=>t.Value.Binding==binding || t.Value.Until<=DateTimeOffset.UtcNow)
            .Select(t=>t.Key).ToList()) tickets.Remove(key);
    }

    internal string Issue(string binding,string name)
    {
        lock (gate)
        {
            var owner=Account(binding);
            if (owner.Exclusive.CurrentCount==0 || vault.Find(binding) is {NeedsLogin:false}) throw Busy();
            RemoveTickets(binding);
            if (tickets.Count>=512) throw new PlanError(429,"Troppe autorizzazioni in corso.");
            var token=OpenAiPlan.Encode(RandomNumberGenerator.GetBytes(32));
            tickets[Digest(token)]=new(binding,name,DateTimeOffset.UtcNow.AddMinutes(10));
            return token;
        }
    }

    internal (string Url,string Name) Begin(string token,int port)
    {
        lock (gate)
        {
            var digest=Digest(token);
            if (!tickets.TryGetValue(digest,out var ticket) || ticket.Login!=null ||
                ticket.Until<=DateTimeOffset.UtcNow) throw Expired();
            if (port is <1024 or >65535) throw new PlanError(400,"Porta locale non valida.");
            var login=OpenAiPlan.BeginServerLogin(vault.HostId,port,vault.Find(ticket.Binding)?.Session.Client);
            tickets[digest]=ticket with { Login=login };
            return (login.Url,ticket.Name);
        }
    }

    internal async Task<string> Finish(string token,string state,string code,string clientId,CancellationToken ct)
    {
        Ticket ticket;
        Owner owner;
        CancellationTokenSource stop;
        lock (gate)
        {
            if (!tickets.Remove(Digest(token),out var found) || found.Login==null ||
                found.Until<=DateTimeOffset.UtcNow) throw Expired();
            ticket=found;
            owner=Account(ticket.Binding);
            if (!owner.Exclusive.Wait(0)) throw Busy();
            owner.Active=stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        }
        var stage="Autorizzazione OpenAI non completata.";
        try
        {
            stop.CancelAfter(TimeSpan.FromSeconds(45));
            var (session,subject)=await plan.FinishServerLogin(ticket.Login!,state,code,clientId,stop.Token);
            try
            {
                stage="Nessun modello ChatGPT disponibile o catalogo non raggiungibile.";
                var model=await plan.SelectModelAsync(session,null,stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                stage="Salvataggio del profilo ChatGPT non riuscito.";
                vault.Update(ticket.Binding,new(subject,session,model));
                return model;
            }
            catch (PlanError) { throw; } // Never revoke a registration already owned by another user.
            catch { await plan.RevokeAsync(session); throw; }
        }
        catch (PlanError) { throw; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new PlanError(504,"Tempo di collegamento ChatGPT esaurito.");
        }
        catch (Exception) when (!ct.IsCancellationRequested) { throw new PlanError(502,stage); }
        finally { Release(owner,stop); }
    }

    private void Release(Owner owner,CancellationTokenSource stop)
    {
        lock (gate)
        {
            owner.Active=null;
            stop.Dispose();
            owner.Exclusive.Release();
        }
    }

    internal async Task Revoke(string binding,CancellationToken ct)
    {
        var owner=Account(binding);
        lock (gate)
        {
            RemoveTickets(binding);
            owner.Active?.Cancel();
        }
        await owner.Exclusive.WaitAsync(ct);
        SavedPlan? saved;
        try
        {
            saved=vault.Find(binding);
            vault.Update(binding,null);
        }
        finally { owner.Exclusive.Release(); }
        if (saved!=null) await plan.RevokeAsync(saved.Session);
    }

    internal async Task<(JsonElement Card,string Model)> Generate(string binding,PlanJob job,CancellationToken ct)
    {
        var owner=Account(binding);
        CancellationTokenSource stop;
        lock (gate)
        {
            if (!owner.Exclusive.Wait(0)) throw Busy();
            owner.Active=stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        }
        try
        {
            stop.CancelAfter(TimeSpan.FromSeconds(85));
            job.Validate();
            var saved=vault.Find(binding);
            if (saved==null || saved.NeedsLogin) throw LoginNeeded();
            try
            {
                // Token rotation must finish even when a browser request is cancelled.
                // Persist the replacement before model discovery or either inference.
                using var renewal=new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var session=await plan.RenewIfDueAsync(saved.Session,renewal.Token);
                if (session!=saved.Session)
                {
                    saved=saved with {Session=session};
                    vault.Update(binding,saved);
                    var model=await plan.SelectModelAsync(session,null,stop.Token);
                    if (model!=saved.Model) vault.Update(binding,saved=saved with { Model=model });
                }
                var card=await CardDraft.GenerateAsync(plan,session,saved.Model,job,Json,stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                return (card,saved.Model);
            }
            catch (OpenAiPlan.RenewalRejected)
            {
                vault.Update(binding,saved with {NeedsLogin=true});
                throw LoginNeeded();
            }
            catch (OpenAiPlan.OpenAiHttpException ex) when (ex.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ||
                ex.Code is "invalid_grant" or "invalid_client" or "invalid_token")
            {
                vault.Update(binding,saved with {NeedsLogin=true});
                throw LoginNeeded();
            }
            catch (OpenAiPlan.OpenAiHttpException ex) when (ex.Status==HttpStatusCode.TooManyRequests)
            {
                throw new PlanError(503,"Limite ChatGPT raggiunto. Controlla la quota del tuo piano.");
            }
        }
        finally { Release(owner,stop); }
    }
}
