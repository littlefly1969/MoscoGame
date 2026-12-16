using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace MoscoGame.Plus;

internal static partial class SelfTest
{
    private static async Task TestServerAsync(OpenAiPlan plan,SimulatedOpenAi provider,string root,CancellationToken ct)
    {
        var data=Directory.CreateDirectory(Path.Combine(root,"vault")).FullName;
        var keys=Directory.CreateDirectory(Path.Combine(root,"keys")).FullName;
        var first=new string('a',64);
        var second=new string('b',64);
        var job=PlanJob.Local("quiz","Conti");
        string host;
        static async Task ExpectError(Func<Task> work,int status)
        {
            try { await work(); }
            catch (PlanError error) when (error.Status==status) { return; }
            throw new InvalidOperationException("Il servizio ha accettato un collegamento non valido.");
        }
        void PrepareCard()
        {
            provider.Outputs.Enqueue(Candidate);
            provider.Outputs.Enqueue("{\"valid\":true,\"card\":"+Candidate+"}");
        }

        using (var vault=new PlanVault(data,keys))
        {
            host=vault.HostId;
            var api=new PersonalPlans(vault,plan);
            async Task<PersonalPlans.Completion> Complete(string value,bool retry=false)
            {
                var (url,name)=api.Begin(value,7070);
                var query=QueryHelpers.ParseQuery(new Uri(url).Query);
                Check(name=="Ada" && query["ext_agent_host_id"]==host,"Host persistente e proprietario");
                Check(query["client_id"]==(retry?ClientId:"dynamic_agent_client"),"Registrazione invariata");
                provider.SetAuthorization(query["redirect_uri"].ToString(),query["nonce"].ToString(),
                    query["code_challenge"].ToString());
                var code="simulated-code-"+(provider.ExchangeAttempts+1);
                return await api.Finish(value,query["state"].ToString(),code,ClientId,ct);
            }
            async Task Failed(string value,string label,bool retry=false)
            {
                try { await Complete(value,retry); }
                catch (PlanError error) when (error.Status==503 && error.Message==label)
                {
                    Check(!api.GetStatus(first).Online && vault.Find(first)==null,"Nessun profilo parziale");
                    await ExpectError(()=>Task.FromResult(api.Begin(value,7070)),401);
                    return;
                }
                throw new InvalidOperationException("Diagnosi mancante "+label);
            }

            var unused=api.Issue(first,"Ada");
            var ticket=api.Issue(first,"Ada");
            await ExpectError(()=>Task.FromResult(api.Begin(unused,7070)),401);
            var revoked=provider.Revocations;
            provider.AllowPlan=false;
            await Failed(ticket,"CHAT_PERMISSIONS_FAILED");
            provider.AllowPlan=true;
            provider.CatalogPadding=4*1024*1024;
            await Failed(api.Issue(first,"Ada"),"CHAT_MODELS_SIZE");
            Check(provider.Revocations==revoked+2,"Revoca delle due sessioni non salvate");
            provider.ExpectedRevocation="rotated";
            provider.CatalogPadding=320*1024;
            provider.RejectGrant=true;
            var denied=await Complete(api.Issue(first,"Ada"));
            Check(!denied.Linked && denied.RetryTicket!=null,"Nuova autorizzazione richiesta");
            await Failed(denied.RetryTicket!,"CHAT_TOKEN_GRANT",true);
            ticket=api.Issue(first,"Ada");
            var retry=await Complete(ticket);
            Check(!retry.Linked && retry.RetryTicket!=null && retry.RetryTicket!=ticket,"Nuovo codice monouso");
            await ExpectError(()=>api.Finish(ticket,"state","code",ClientId,ct),401);
            provider.RejectGrant=false;
            var completed=await Complete(retry.RetryTicket!,true);
            Check(completed.Linked && completed.Model=="gpt-6.10-pro" && api.GetStatus(first).Online,
                "Modello e identità del profilo server con catalogo esteso");
            await ExpectError(()=>api.Finish(retry.RetryTicket!,"state","code",ClientId,ct),401);
            provider.CatalogPadding=0;
            await ExpectError(()=>api.Generate(second,job,ct),503);
            var one=vault.Find(first)!;
            await ExpectError(()=>Task.Run(()=>vault.Update(second,one with {
                Session=one.Session with { Client="other_client" } })),409);
            await ExpectError(()=>Task.Run(()=>vault.Update(second,one with { Subject="other_subject" })),409);
            vault.Update(second,one with { Subject="other_subject",
                Session=one.Session with { Client="other_client",Access="second-owner-access",Refresh="second-refresh" } });
            vault.Update(first,one with { Session=one.Session with { Expires=DateTimeOffset.UtcNow } });
            var file=Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(data,"accounts.bin")));
            Check(!file.Contains(Refresh) && !file.Contains("second-owner-access") &&
                !file.Contains("simulated-subject"),"Cifratura archivio");
        }

        using (var vault=new PlanVault(data,keys))
        {
            var api=new PersonalPlans(vault,plan);
            Check(vault.HostId==host && api.GetStatus(second).Online,"Ripristino dei due account");
            provider.ExpectedBearer="second-owner-access";
            PrepareCard();
            var generated=await api.Generate(second,job,ct);
            Check(generated.Card.GetProperty("answer").GetString()=="cinque","Solo il token del secondo organizzatore");
            provider.ExpectedBearer="updated";
            PrepareCard();
            await api.Generate(first,job,ct);
            Check(vault.Find(first)?.Session.Refresh=="rotated" &&
                vault.Find(second)?.Session.Refresh=="second-refresh","Rinnovo isolato");
        }
        using (var vault=new PlanVault(data,keys))
        {
            Check(vault.Find(first)?.Session.Refresh=="rotated","Persistenza del token ruotato");
            var api=new PersonalPlans(vault,plan);
            var expired=vault.Find(second)!;
            vault.Update(second,expired with {Session=expired.Session with {Refresh="",Expires=DateTimeOffset.UtcNow}});
            await ExpectError(()=>api.Generate(second,job,ct),503);
            Check(api.GetStatus(second).NeedsLogin,"Richiesta di nuova autorizzazione");
            api.Issue(second,"Beppe");
            Check(api.GetStatus(second).Pending,"Codice di rinnovo visibile");
            vault.Update(second,expired);
            var before=provider.Revocations;
            await api.Revoke(first,ct);
            Check(provider.Revocations==before+1 && vault.Find(first)==null &&
                api.GetStatus(second).Online,"Revoca del solo primo organizzatore");
            await ExpectError(()=>api.Generate(first,job,ct),503);
        }
        var path=Path.Combine(data,"accounts.bin");
        var changed=File.ReadAllBytes(path);
        changed[^1]^=1;
        File.WriteAllBytes(path,changed);
        try { using var broken=new PlanVault(data,keys); }
        catch (CryptographicException)
        {
            Console.WriteLine("OK: server OAuth, isolamento di due piani, riavvio, rinnovo, revoca e integrità del volume.");
            return;
        }
        throw new InvalidOperationException("Archivio manomesso accettato.");
    }
}
