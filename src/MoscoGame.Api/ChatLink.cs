using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

// Only the digest of the local connector's MoscoGame secret persists. Requests
// live in the single game server process and are never replayed after a restart.
public sealed class ChatLink(NpgsqlDataSource pool)
{
    private sealed class Job(string game, string topic, int difficulty)
    {
        internal readonly string Id = Identity.Id();
        internal readonly string Game = game;
        internal readonly string Topic = topic;
        internal readonly int Difficulty = difficulty;
        internal bool Claimed;
        internal readonly TaskCompletionSource<Card?> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Slot
    {
        internal long LastPoll;
        internal Job? Pending;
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
        lock (gate)
            return new { linked = digest != null, online = digest != null && slots.TryGetValue(digest, out var slot) && slot.Online };
    }

    private async Task<object> Change(Actor actor, bool revoke)
    {
        var token = Identity.Secret();
        await using var db = await pool.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        await db.Exec("SELECT id FROM accounts WHERE id=$1 FOR UPDATE", actor.Id);
        var previous = await db.Scalar("DELETE FROM chat_links WHERE owner_id=$1 RETURNING digest", actor.Id);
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
    internal async Task<Card> Generate(Actor actor, string game, string topic, int? difficulty, CancellationToken ct)
    {
        if (game is not ("quiz" or "draw" or "words" or "lips" or "discover") ||
            topic.Length > 100 || topic.Any(char.IsControl) || difficulty is < 1 or > 3)
            throw Fault.Invalid("Gioco, tema o difficoltà non validi.");
        var digest = await Digest(actor) ?? throw new Fault(403,"Collega prima il tuo profilo ChatGPT dalla regia.");
        var request = new Job(game,topic.Trim(),difficulty ?? 2);
        Slot slot;
        lock (gate)
        {
            if (!slots.TryGetValue(digest, out var current) || !current.Online)
                throw new Fault(503,"Avvia il connettore ChatGPT sul tuo computer o scegli il catalogo.");
            if (current.Pending != null) throw new Fault(409,"È già in corso una generazione sul tuo profilo ChatGPT.");
            slot = current;
            slot.Pending = request;
        }
        try
        {
            return await request.Completion.Task.WaitAsync(TimeSpan.FromSeconds(50),ct)
                ?? throw new Fault(503,"Generazione interrotta o carta non valida. Controlla il connettore ChatGPT.");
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

    public record PollRequest(string? Id);
    public record ResultRequest(string Id, JsonElement Card);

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
            slot.LastPoll = Environment.TickCount64;
            var job = slot.Pending;
            if (input.Id != null && (job == null || !job.Claimed || input.Id != job.Id))
                throw Expired();
            if (job == null || job.Claimed) return new { job = (object?)null };
            job.Claimed = true;
            return new { job = new { job.Id, job.Game, job.Topic, job.Difficulty } };
        }
    }

    private async Task<object> Complete(HttpContext ctx, ResultRequest input)
    {
        var (digest,_) = await Connector(ctx);
        Job pending;
        lock (gate)
        {
            if (!slots.TryGetValue(digest,out var slot) || slot.Pending is not { Claimed: true } job ||
                job.Id != input.Id || job.Completion.Task.IsCompleted) throw Expired();
            pending = job;
        }
        Card? card = null;
        var invalid = false;
        if (input.Card.ValueKind != JsonValueKind.Null)
        {
            try
            {
                if (input.Card.ValueKind != JsonValueKind.Object || input.Card.GetRawText().Length > 16384)
                    throw new InvalidOperationException();
                var parsed = CardService.ParseImport(input.Card.GetRawText());
                if (parsed.Game != pending.Game) throw new InvalidOperationException();
                parsed.Id = Identity.Id();
                card = parsed;
            }
            catch (InvalidOperationException) { invalid = true; }
        }
        lock (gate)
            if (!slots.TryGetValue(digest,out var slot) || slot.Pending != pending ||
                !pending.Completion.TrySetResult(card)) throw Expired();
        if (invalid) throw Fault.Invalid("La carta ricevuta non corrisponde alla richiesta.");
        return new { received = true };
    }

    public static void Map(WebApplication app)
    {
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
