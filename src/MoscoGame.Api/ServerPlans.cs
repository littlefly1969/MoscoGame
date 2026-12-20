using System.Net.Sockets;
using System.Text.Json;
using MoscoGame.Cards;
using MoscoGame.Core;

namespace MoscoGame.Api;

// No HTTP listener for the worker. Only the API and the worker mount this socket directory.
public sealed class ServerPlans : IDisposable
{
    private readonly HttpClient? http;
    internal bool Enabled=>http!=null;
    public ServerPlans(IConfiguration config)
    {
        if (config["MOSCO_PLAN_SOCKET"] is not {Length:>0} path) return;
        var handler=new SocketsHttpHandler
        {
            AllowAutoRedirect=false,UseProxy=false,UseCookies=false,
            ConnectTimeout=TimeSpan.FromSeconds(3),
            ConnectCallback=async (_,ct)=>
            {
                var socket=new Socket(AddressFamily.Unix,SocketType.Stream,ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(path),ct);
                    return new NetworkStream(socket,ownsSocket:true);
                }
                catch { socket.Dispose(); throw; }
            }
        };
        http=new HttpClient(handler){BaseAddress=new Uri("http://localhost/"),
            Timeout=TimeSpan.FromSeconds(245),MaxResponseContentBufferSize=1024*1024};
    }

    private static Fault Offline()=>new(503,"Servizio ChatGPT del server non disponibile.");
    private sealed record Problem(string Error, PlanReport? Report=null);
    internal async Task<T> Call<T>(string action,object input,CancellationToken ct=default) where T:class
    {
        if (http==null) throw Offline();
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(action switch {"generate"=>240,"finish"=>50,"models" or "catalog"=>12,"revoke"=>35,_=>5}));
            using var response=await http.PostAsJsonAsync(action,input,timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                var problem=await response.Content.ReadFromJsonAsync<Problem>(timeout.Token);
                if (problem==null) throw Offline();
                throw new Fault((int)response.StatusCode,problem.Error) { Report=problem.Report };
            }
            return await response.Content.ReadFromJsonAsync<T>(timeout.Token)??throw Offline();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is
            OperationCanceledException or HttpRequestException or JsonException or IOException or SocketException)
        {
            throw Offline();
        }
    }
    public void Dispose()=>http?.Dispose();
}

public sealed partial class ChatLink
{
    public sealed record PairPort(int Port);
    public sealed record PairReturn(string State,string Code,string ClientId);
    private sealed record ServerStatus(bool Pending,bool NeedsLogin,bool Online,string Model);
    private sealed record Ticket(string Token);
    private sealed record AuthorizationStart(string Url,string Name);
    private sealed record AuthorizationEnd(bool Linked,string Model,string? RetryTicket=null);
    private sealed record Removed(bool Revoked);
    private sealed record ServerResult(JsonElement Card,string Model,bool Reviewed,PlanReport? Report=null);
    private static bool IsServer(string? digest)=>digest?.StartsWith("server:",StringComparison.Ordinal)==true;
    private static string Binding(Actor actor,string digest)=>Identity.Hash(actor.Id+":"+digest);

    private async Task<object> ServerLink(Actor actor,CancellationToken ct)
    {
        if (actor.Role!="user") throw Fault.Denied();
        await using var db=await pool.OpenConnectionAsync(ct);
        await using var tx=await db.BeginTransactionAsync(ct);
        await db.Exec("SELECT id FROM accounts WHERE id=$1 FOR UPDATE",actor.Id);
        var digest=await db.Scalar("SELECT digest FROM chat_links WHERE owner_id=$1",actor.Id);
        if (digest!=null && !IsServer(digest))
            throw new Fault(409,"Revoca prima il connettore locale.");
        if (digest==null)
        {
            digest="server:"+Identity.Id();
            await db.Exec("INSERT INTO chat_links(owner_id,digest) VALUES ($1,$2)",actor.Id,digest);
        }
        var result=await server.Call<Ticket>("issue",new {id=Binding(actor,digest),actor.Name},ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private async Task<object> RemoteStatus(Actor actor,string digest)
    {
        try
        {
            var state=await server.Call<ServerStatus>("status",new {id=Binding(actor,digest)});
            return new {linked=true,server=true,serverAvailable=true,compatible=true,
                state.Pending,state.NeedsLogin,state.Online,state.Model};
        }
        catch (Fault)
        {
            return new {linked=true,server=true,serverAvailable=server.Enabled,online=false,unavailable=true};
        }
    }

    private static ReviewedDeck ValidateResult(Job job,JsonElement value,string model)
    {
        var game=job.Game;
        if(job.Model!="" && job.Model!=model) throw new InvalidOperationException();
        var people=job.People;
        if (value.ValueKind!=JsonValueKind.Object || value.GetRawText().Length>PlanCards.MaxOutputChars(people,job.Editorial) ||
            string.IsNullOrWhiteSpace(model) || model.Length>160 || model.Any(char.IsControl))
            throw new InvalidOperationException();
        if(job.Editorial is {PlanCount:>0} planning)
        {
            if((job.People?.Model ?? job.Sketch?.Model ?? job.Songbook?.Model) is {Length:>0} selected && selected!=model)
                throw new InvalidOperationException();
            return new([],model,Topics:planning.ReadPlan(value,game));
        }
        if(job.Editorial is {} groupRequest && PlanCards.IsTextGame(game) &&
            (groupRequest.Direct || groupRequest.Count>1 && game!="words"))
        {
            if(!value.TryGetProperty("cards",out var cards) || cards.ValueKind!=JsonValueKind.Array ||
                cards.GetArrayLength()>groupRequest.Count) throw new CardRuleException("fields");
            // Legacy connectors only deliver exact matches and omit ratings.
            bool rated=value.TryGetProperty("ratings",out var ratings);
            if(groupRequest.Direct && !rated) throw new CardRuleException("fields");
            if(rated && (!(groupRequest.ReturnRatings || groupRequest.Direct) || ratings.ValueKind!=JsonValueKind.Array ||
                ratings.GetArrayLength()!=cards.GetArrayLength())) throw new CardRuleException("fields");
            var result=new List<Card>();
            var levels=new List<int>();
            var seen=new HashSet<string>();
            var answers=new HashSet<string>();
            for(int i=0;i<cards.GetArrayLength();i++)
            {
                var level=job.Profile.Difficulty;
                if(rated && (ratings[i].ValueKind!=JsonValueKind.Number || !ratings[i].TryGetInt32(out level)
                    || level is <1 or >3)) continue;
                try
                {
                    if(groupRequest.Direct && groupRequest.Targets==null && level!=job.Profile.Difficulty) continue;
                    if(cards[i].ValueKind!=JsonValueKind.Object || cards[i].TryGetProperty("cards",out _)) continue;
                    var item=PlanCards.ParseGenerated(game,cards[i].GetRawText()).Single();
                    if(!groupRequest.Allows(game,item.Answer) || !seen.Add(CardService.Fingerprint(item)) ||
                        !answers.Add(PersonSheet.Key(game=="quiz" && groupRequest.Direct ? item.Prompt : item.Answer))) continue;
                    item.Id=Identity.Id();
                    result.Add(item);
                    levels.Add(level);
                }
                catch(Exception e) when(e is InvalidOperationException or JsonException or ArgumentException or FormatException) { }
            }
            if(result.Count==0) throw new CardRuleException("fields");
            return new(result,model,Ratings:rated ? levels.ToArray() : null);
        }
        if (game=="people" && people!=null)
        {
            if (people.Model.Length>0 && people.Model!=model) throw new InvalidOperationException();
            var group=PersonSheet.ReadDelivery(value,people);
            var accepted=group.People.Where(c=>job.Editorial?.Allows(game,c.Name)!=false &&
                (job.Editorial is not {FaceDifficulty:>0} p || p.FaceDifficulty==c.Difficulty)).ToArray();
            if(accepted.Length==0 && group.People.Length>0) throw new CardRuleException("fields");
            return new([],model,accepted,Skipped:group.Skipped);
        }
        if (game=="songbook" && job.Songbook is {} request)
        {
            if (request.Model.Length>0 && request.Model!=model) throw new InvalidOperationException();
            var song=SongSheet.Read(value,request,job.Editorial?.Targets!=null ? 0 : job.Profile.Difficulty);
            if(job.Editorial?.Allows(game,song.Title,song.Artist)==false) throw new CardRuleException("songMetadata");
            return new([],model,Song:song);
        }
        if(job.Sketch?.Model is {Length:>0} drawingModel && drawingModel!=model) throw new InvalidOperationException();
        if(game=="sketch" && job.Editorial?.Targets!=null)
        {
            if(!value.TryGetProperty("rating",out var rating) || rating.ValueKind!=JsonValueKind.Number ||
                !rating.TryGetInt32(out int level) || level is <1 or >3 || !value.TryGetProperty("card",out var drawing))
                throw new CardRuleException("fields");
            var checkedDrawing=PlanCards.ParseGenerated(game,drawing.GetRawText()).Single();
            checkedDrawing.Id=Identity.Id();
            return new([checkedDrawing],model,Ratings:[level]);
        }
        var parsed=job.Words is {} words
            ? WordBatch.Inspect(value.GetRawText(),words).RequireCards().Take(words.Count).ToList()
            : PlanCards.ParseGenerated(game,value.GetRawText());
        if(job.Editorial is {} requestDetails)
        {
            parsed.RemoveAll(c=>!requestDetails.Allows(game,c.Answer));
            if(parsed.Count==0) throw new CardRuleException("fields");
        }
        foreach (var card in parsed) card.Id=Identity.Id();
        return new(parsed,model);
    }

    private async Task<ReviewedDeck> ServerGenerate(Actor actor,string digest,Job job,CancellationToken ct)
    {
        var p=job.Profile;
        var result=await server.Call<ServerResult>("generate",new {id=Binding(actor,digest),
            job=new {job.Id,job.Game,p.Topic,p.Difficulty,p.Audience,p.AdultsOnly,p.ExplicitContent,
                job.Instructions,job.Choices,job.People,job.Sketch,job.Songbook,job.Model,job.Words,job.Editorial}},ct);
        if (!result.Reviewed || await Digest(actor)!=digest)
            throw new Fault(503,"Collegamento ChatGPT cambiato o verifica non completata.");
        try { return ValidateResult(job,result.Card,result.Model) with { Report=result.Report }; }
        catch (CardRuleException ex)
        {
            var report=(result.Report ?? new PlanReport(result.Model,"validate","invalid",null,null,0))
                with {Stage="validate",Reason="invalid",CardIssue=ex.Issue};
            throw new Fault(503,report.Describe()) { Report=report };
        }
        catch (WordValidationException ex)
        {
            var report=(result.Report ?? new PlanReport(result.Model,"validate","invalid",null,null,0))
                with {Stage="validate",Reason="invalid",WordIssue=ex.Issue};
            throw new Fault(503,report.Describe()) { Report=report };
        }
        catch (SketchValidationException ex)
        {
            var report=(result.Report ?? new PlanReport(result.Model,"validate","invalid",null,null,0))
                with {Stage="validate",Reason="invalid",DrawingIssue=ex.Issue};
            throw new Fault(503,report.Describe()) { Report=report };
        }
        catch (PersonValidationException ex)
        {
            var report=(result.Report ?? new PlanReport(result.Model,"validate","invalid",null,null,0))
                with {Stage="validate",Reason="invalid",Issue=ex.Issue};
            throw new Fault(503,report.Describe()) { Report=report };
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or ArgumentException or FormatException)
        {
            throw new Fault(503,"Controlla il modello e il formato della risposta del connettore.")
                {Report=job.Editorial==null?null:new PlanReport(result.Model,"validate","format",null,null,0)};
        }
    }

    private static string ServerToken(HttpContext c)
    {
        var value=c.Request.Headers.Authorization.ToString();
        if (value.Length!=50 || !value.StartsWith("Bearer ",StringComparison.Ordinal) ||
            value[7..].Any(ch=>!char.IsAsciiLetterOrDigit(ch) && ch is not '-' and not '_'))
            throw Fault.Unauthorized();
        return value[7..];
    }

    private static void MapServer(WebApplication app)
    {
        // Fixed, harmless quiz. Use the actual connector, both calls and the normal
        // game validator. Never consult a reserve, create a room or save the card.
        app.MapPost("/api/chat/test",async (HttpContext c,Identity auth,ChatLink link)=>
        {
            var actor=await auth.Authenticate(c);
            var result=await link.Generate(actor,"quiz",new PartyProfile("Calcolo elementare",1),
                PlanCards.DefaultInstructions("quiz"),[],c.RequestAborted);
            return new { source="chatgpt", result.Model, result.Report,
                message="Domanda generata, revisionata e convalidata. Carta di prova scartata." };
        });
        app.MapGet("/api/chat/models",async (HttpContext c,Identity auth,ChatLink link,ServerPlans plans)=>
        {
            var actor=await auth.Authenticate(c);
            var digest=await link.Digest(actor);
            if (!IsServer(digest)) throw Fault.Denied();
            if(c.Request.Query["details"]=="true")
                return (object)await plans.Call<JsonElement[]>("catalog",new {id=Binding(actor,digest!)},c.RequestAborted);
            return await plans.Call<string[]>("models",new {id=Binding(actor,digest!)},c.RequestAborted);
        });
        app.MapGet("/chatgpt-pair.py",async (HttpContext c,Identity auth)=>
        {
            await auth.Authenticate(c);
            var file=typeof(ChatLink).Assembly.GetManifestResourceStream("MoscoGame.ChatPair.py")!;
            return Results.File(file,"application/octet-stream","chatgpt-pair.py");
        });
        app.MapPost("/api/chat/server/link",async (HttpContext c,Identity auth,ChatLink link)=>
            await link.ServerLink(await auth.Authenticate(c),c.RequestAborted));
        // Bearer ticket is single use and bound to the initiating organizer inside the worker.
        // Never take an account ID, issuer URL, redirect URI or a session token from the body.
        app.MapPost("/api/chat/server/start",(HttpContext c,PairPort input,ServerPlans plans)=>
            plans.Call<AuthorizationStart>("start",new {token=ServerToken(c),input.Port},c.RequestAborted));
        app.MapPost("/api/chat/server/finish",(HttpContext c,PairReturn input,ServerPlans plans)=>
            plans.Call<AuthorizationEnd>("finish",new {token=ServerToken(c),input.State,input.Code,input.ClientId},c.RequestAborted));
    }
}
