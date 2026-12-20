using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

// Only the digest of the local connector's MoscoGame secret persists. Requests
// live in the single game server process and are never replayed after a restart.
public sealed partial class ChatLink(NpgsqlDataSource pool,ServerPlans server)
{
    private sealed class Job(string game, PartyProfile profile, string instructions, List<MusicChoice> choices, PeopleRequest? people, SketchRequest? sketch, SongRequest? songbook,string model,WordRequest? words,EditorialRequest? editorial)
    {
        internal readonly string Id = Identity.Id();
        internal readonly string Game = game;
        internal readonly PeopleRequest? People = people;
        internal readonly SketchRequest? Sketch = sketch;
        internal readonly string Model = model;
        internal readonly SongRequest? Songbook = songbook;
        internal readonly WordRequest? Words = words;
        internal readonly EditorialRequest? Editorial = editorial;
        internal readonly PartyProfile Profile = profile;
        internal readonly string Instructions = instructions;
        internal readonly List<MusicChoice> Choices = choices;
        internal string? ClaimedModel;
        internal PlanReport? Failure;
        internal readonly TaskCompletionSource<ReviewedDeck?> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Slot
    {
        internal long LastPoll;
        internal bool Editorial;
        internal bool Direct;
        internal Job? Pending;
        internal string Model = "";
        internal bool Online => Environment.TickCount64 - LastPoll < 12000;
    }

    private readonly Dictionary<string,Slot> slots = [];
    private readonly Lock gate = new();

    private async Task<string?> Digest(Actor actor)
    {
        if (actor.Role != "user") throw Fault.Denied();
        await using var db = await pool.OpenConnectionAsync();
        return await db.Scalar("SELECT digest FROM chat_links WHERE owner_id=$1", actor.Id);
    }

    private async Task<object> Status(Actor actor)
    {
        var digest = await Digest(actor);
        if (IsServer(digest)) return await RemoteStatus(actor,digest!);
        lock (gate)
        {
            var slot = digest==null ? null : slots.GetValueOrDefault(digest);
            var online = slot?.Online == true;
            return new { serverAvailable=server.Enabled,server=false,linked=digest!=null,online,compatible=online && slot!.Model.Length>0,model=online ? slot!.Model : "" };
        }
    }

    private async Task<object> Change(Actor actor, bool revoke)
    {
        var token = Identity.Secret();
        await using var db = await pool.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        await db.Exec("SELECT id FROM accounts WHERE id=$1 FOR UPDATE", actor.Id);
        var previous = await db.Scalar("DELETE FROM chat_links WHERE owner_id=$1 RETURNING digest", actor.Id);
        if (IsServer(previous))
        {
            if (!revoke) throw new Fault(409,"Revoca prima il collegamento sul server.");
            await server.Call<Removed>("revoke",new {id=Binding(actor,previous!)});
        }
        if (!revoke)
            await db.Exec("INSERT INTO chat_links(owner_id,digest) VALUES ($1,$2)", actor.Id, Identity.Hash(token));
        await tx.CommitAsync();
        lock (gate)
            if (previous != null && slots.Remove(previous, out var old))
                old.Pending?.Completion.TrySetResult(null);
        return revoke ? new { revoked = true } : new { token };
    }

    // One active request per owner. Do not retain a database connection while
    // the local app runs inference, or silently retry a potentially paid request.
    internal async Task<ReviewedDeck> Generate(Actor actor, string game, PartyProfile profile,
        string instructions, List<MusicChoice> choices, CancellationToken ct, PeopleRequest? people=null,SketchRequest? sketch=null,SongRequest? songbook=null,string model="",WordRequest? words=null,
        EditorialRequest? editorial=null,bool background=false)
    {
        using var turn=await TakeTurn(actor.Id,background,ct);
        var digest = await Digest(actor) ?? throw new Fault(403,"Profilo ChatGPT non collegato.");
        editorial?.Validate(game);
        songbook?.Validate();
        words?.Validate();
        if (words!=null && game!="words") throw Fault.Invalid("Lotto di parole non valido.");
        var request = new Job(game,profile,instructions,choices,people,sketch,songbook,model,words,editorial);
        if (IsServer(digest)) return await ServerGenerate(actor,digest,request,ct);
        Slot slot;
        lock (gate)
        {
            if (!slots.TryGetValue(digest, out var current) || !current.Online)
                throw new Fault(503,"Avvia il connettore ChatGPT sul tuo computer o scegli un mazzo.");
            if (current.Model.Length==0) throw new Fault(503,"Aggiorna il connettore ChatGPT sul computer.");
            if (current.Pending != null) throw new Fault(409,"È già in corso una generazione sul tuo profilo ChatGPT.");
            if ((people?.Model ?? sketch?.Model ?? songbook?.Model ?? model) is {Length:>0} selected && selected!=current.Model)
                throw Fault.Invalid("Seleziona il modello attivo sul connettore locale.");
            slot = current;
            slot.Pending = request;
        }
        try
        {
            var end = Environment.TickCount64 + (editorial==null?90000:240000);
            var result = request.Completion.Task;
            while (!result.IsCompleted)
            {
                var remaining = end - Environment.TickCount64;
                if (remaining <= 0) throw new TimeoutException();
                if (await Task.WhenAny(result,Task.Delay((int)Math.Min(2000,remaining),ct)) == result) break;
                ct.ThrowIfCancellationRequested();
                lock (gate)
                    if (!slot.Online && !result.IsCompleted)
                        throw new Fault(503,"Il connettore ChatGPT si è disconnesso.");
            }
            if (await result is {} deck) return deck;
            if (request.Failure is {} report) throw new Fault(503,report.Describe()) { Report=report };
            throw new Fault(503,"Generazione interrotta o carta non valida. Controlla il connettore ChatGPT.")
                {Report=background?new PlanReport(request.ClaimedModel??"","validate","format",null,null,0):null};
        }
        catch (TimeoutException)
        {
            throw new Fault(504,"Il connettore ChatGPT non ha risposto in tempo.");
        }
        finally
        {
            lock (gate) slot.Pending = null;
        }
    }

    private async Task<(string Digest,string Owner)> Connector(HttpContext ctx)
    {
        var bearer = ctx.Request.Headers.Authorization.ToString();
        if (bearer.Length != 50 || !bearer.StartsWith("Bearer ", StringComparison.Ordinal))
            throw Fault.Unauthorized();
        var digest = Identity.Hash(bearer[7..]);
        await using var db = await pool.OpenConnectionAsync(ctx.RequestAborted);
        var owner = await db.Scalar("""
            SELECT a.name FROM chat_links l JOIN accounts a ON a.id=l.owner_id WHERE l.digest=$1
            """,digest) ?? throw Fault.Unauthorized();
        RequestLimits.Session(ctx, digest);
        return (digest, owner);
    }

    public record PollRequest(string? Id, int Protocol=0, string? Model=null);
    public record ResultRequest(string Id, JsonElement Card, bool Reviewed=false, string? Model=null, PlanReport? Report=null);

    private static Fault Expired() => new(409,"Richiesta ChatGPT scaduta o già completata.");

    private async Task<object> Poll(HttpContext ctx, PollRequest input)
    {
        var (digest,_) = await Connector(ctx);
        lock (gate)
        {
            if (!slots.TryGetValue(digest, out var slot))
            {
                foreach (var old in slots.Where(x => !x.Value.Online && x.Value.Pending == null).Select(x=>x.Key).ToList())
                    slots.Remove(old);
                if (slots.Count >= 128) throw new Fault(429,"Troppi connettori attivi.");
                slots[digest] = slot = new Slot();
            }
            var job = slot.Pending;
            if (input.Protocol!=2)
            {
                if (!slot.Online || slot.Model.Length==0) { slot.LastPoll=Environment.TickCount64; slot.Model=""; }
                return new { job=(object?)null };
            }
            if (string.IsNullOrWhiteSpace(input.Model) || input.Model.Length>160 || input.Model.Any(char.IsControl))
                throw Fault.Invalid("Modello mancante o non valido.");
            if (input.Id!=null && (job==null || input.Id!=job.Id ||
                job.ClaimedModel!=input.Model || job.Completion.Task.IsCompleted)) throw Expired();
            slot.LastPoll=Environment.TickCount64;
            slot.Model=input.Model;
            slot.Editorial=ctx.Request.Query["editorial"]=="true";
            slot.Direct=slot.Editorial && ctx.Request.Query["individual"]=="true";
            if (job==null || job.ClaimedModel!=null) return new { job=(object?)null };
            job.ClaimedModel=input.Model;
            var p=job.Profile;
            return new { job=new { job.Id,job.Game,p.Topic,p.Difficulty,p.Audience,
                p.AdultsOnly,p.ExplicitContent,job.Instructions,job.Choices,job.People,job.Sketch,job.Songbook,job.Model,job.Words,job.Editorial } };
        }
    }

    private async Task<object> Complete(HttpContext ctx, ResultRequest input)
    {
        var (digest,_) = await Connector(ctx);
        Job pending;
        lock (gate)
        {
            if (!slots.TryGetValue(digest,out var slot) || slot.Pending is not { ClaimedModel: not null } job ||
                job.Id != input.Id || job.Completion.Task.IsCompleted) throw Expired();
            pending = job;
        }
        ReviewedDeck? deck = null;
        SketchIssue? rejectedDrawing = null;
        WordIssue? rejectedWord = null;
        CardIssue? rejectedCard = null;
        PersonIssue? rejectedPerson = null;
        var invalid = false;
        if (input.Card.ValueKind != JsonValueKind.Null)
        {
            try
            {
                if (!input.Reviewed || input.Model!=pending.ClaimedModel) throw new InvalidOperationException();
                deck=ValidateResult(pending,input.Card,pending.ClaimedModel!);
            }
            catch (CardRuleException ex)
            {
                invalid=true;
                rejectedCard=ex.Issue;
            }
            catch (PersonValidationException ex)
            {
                invalid=true;
                rejectedPerson=ex.Issue;
            }
            catch (WordValidationException ex)
            {
                // An older connector may deliver an already archived subject.
                // Acknowledge receipt so it keeps polling for the replacement.
                invalid=pending.Words==null || ex.Issue.Rule!="duplicate";
                rejectedWord=ex.Issue;
            }
            catch (SketchValidationException ex)
            {
                invalid=true;
                rejectedDrawing=ex.Issue;
            }
            catch (Exception ex) when (ex is InvalidOperationException or JsonException or ArgumentException or FormatException)
            { invalid=true; }
        }
        lock (gate)
        {
            if (!slots.TryGetValue(digest,out var slot) || slot.Pending != pending ||
                pending.Completion.Task.IsCompleted) throw Expired();
            if (rejectedDrawing!=null || rejectedWord!=null || rejectedCard!=null || rejectedPerson!=null)
                pending.Failure=new PlanReport(pending.ClaimedModel!,"validate","invalid",null,null,0)
                    { DrawingIssue=rejectedDrawing,WordIssue=rejectedWord,CardIssue=rejectedCard,Issue=rejectedPerson };
            else if (!invalid && input.Model==pending.ClaimedModel && input.Report is {} report &&
                (report.QuizIssue==null || pending.Game=="quiz") &&
                (report.GuillotineIssue==null || pending.Game=="guillotine") &&
                (report.Issue==null || pending.Game=="people") &&
                (report.DrawingIssue==null || pending.Game=="sketch") &&
                (report.WordIssue==null || pending.Game=="words") && report.Matches(pending.ClaimedModel!,deck!=null))
            {
                if (deck!=null) deck=deck with { Report=report };
                else pending.Failure=report;
            }
            if (!pending.Completion.TrySetResult(deck)) throw Expired();
        }
        if (invalid) throw Fault.Invalid("La carta ricevuta non corrisponde alla richiesta.");
        return new { received = true };
    }

    public static void Map(WebApplication app)
    {
        MapServer(app);
        app.MapGet("/api/chat", async (HttpContext c, Identity auth, ChatLink link) =>
            await link.Status(await auth.Authenticate(c)));
        app.MapPost("/api/chat/link", async (HttpContext c, Identity auth, ChatLink link) =>
            await link.Change(await auth.Authenticate(c),false));
        app.MapPost("/api/chat/revoke", async (HttpContext c, Identity auth, ChatLink link) =>
            await link.Change(await auth.Authenticate(c),true));
        app.MapGet("/api/chat/owner", async (HttpContext c, ChatLink link) =>
            new { name = (await link.Connector(c)).Owner });
        app.MapPost("/api/chat/poll", (HttpContext c, ChatLink link, PollRequest input) => link.Poll(c,input));
        app.MapPost("/api/chat/result", (HttpContext c, ChatLink link, ResultRequest input) => link.Complete(c,input));
    }
}
