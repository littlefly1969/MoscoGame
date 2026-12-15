using MoscoGame.Core;
using MoscoGame.Cards;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public record Generation(string Game, string Topic, int? Difficulty, string? Provider = null);

public sealed partial class Rooms
{
    private async Task<Card> Generate(Actor actor, string game, string topic, int? difficulty, string? provider, CancellationToken ct)
    {
        if (game is not ("words" or "draw" or "quiz" or "lips" or "discover") || topic.Length > 100 || difficulty is < 1 or > 3)
            throw Fault.Invalid("Gioco o argomento non valido per la generazione.");
        if (provider == "chatgpt") return await chat.Generate(actor,game,topic,difficulty,ct);
        if (provider is not (null or "api")) throw Fault.Invalid("Sorgente AI non riconosciuta.");
        var allowed = (config["MOSCO_AI_ALLOWED_IDS"] ?? "").Split(',',StringSplitOptions.TrimEntries);
        if (!allowed.Contains(actor.Id)) throw new Fault(403,"Generazione AI non abilitata per questo account.");
        if (!config.GetValue("MOSCO_AI_ENABLED",false))
            throw new Fault(503,"Generazione disattivata. Scegli una carta dal catalogo.");
        // Each candidate entails at most two API calls, including a separate review.
        // Reserve before inference, without holding the database connection over the network.
        var budget = Math.Clamp(config.GetValue("MOSCO_AI_DAILY_REQUESTS",40),2,1000);
        string reservation;
        await using (var db = await pool.OpenConnectionAsync(ct))
        {
            await using var tx = await db.BeginTransactionAsync(ct);
            await db.Exec("SELECT pg_advisory_xact_lock(46732493)");
            reservation = await db.Scalar("""
                INSERT INTO generation_usage(account_id,day,game)
                SELECT $1,(now() AT TIME ZONE 'UTC')::date,$2 WHERE
                  (SELECT count(*) FROM generation_usage WHERE day=(now() AT TIME ZONE 'UTC')::date)<$3
                RETURNING id::text
                """,actor.Id,game,budget/2) ?? throw new Fault(429,"Quota giornaliera AI esaurita.");
            await tx.CommitAsync(ct);
        }
        try
        {
            var generated = await cards.GeneratePreviewAsync(new CardQuery(game,topic,difficulty),ct);
            await using var db = await pool.OpenConnectionAsync(ct);
            await db.Exec("UPDATE generation_usage SET status='completed',tokens=$2::int WHERE id=$1::bigint",
                reservation,(object?)generated.Info.Tokens ?? DBNull.Value);
            return generated.Card;
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or
            JsonException or TimeoutException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new Fault(503,"Generazione non disponibile. Controlla configurazione, quota o argomento, oppure scegli il catalogo.");
        }
    }

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/rooms", async (HttpContext c, Identity auth, Rooms rooms) =>
            await rooms.List(await auth.Authenticate(c)));
        app.MapPost("/api/rooms", async (RoomName body, HttpContext c, Identity auth, Rooms rooms) =>
            await rooms.Create(body,await auth.Authenticate(c)));
        app.MapPost("/api/enter", async (PairCode body, HttpContext c, Identity auth, Rooms rooms) =>
            await rooms.Enter(body,await auth.Authenticate(c)));
        app.MapGet("/api/rooms/{id}", async (string id, HttpContext c, Identity auth, Rooms rooms) =>
            await rooms.View(id,await auth.Authenticate(c,allowTv:true,allowGuest:true)));
        app.MapPost("/api/rooms/{id}/moves", async (string id, JsonElement body, HttpContext c,
            Identity auth, Rooms rooms) =>
        {
            var actor = await auth.Authenticate(c,allowGuest:true);
            await rooms.Move(id,actor,body,c.RequestAborted);
            return await rooms.View(id,actor);
        });
        app.MapGet("/api/controllers", async (HttpContext c, Identity auth, NpgsqlDataSource pool) =>
        {
            var owner = await auth.Authenticate(c);
            await using var db = await pool.OpenConnectionAsync();
            return await Inventory(db,owner.Id);
        });
        app.MapPost("/api/controllers", async (ControllerName body, HttpContext c, Identity auth, Rooms rooms) =>
            await rooms.RegisterController(await auth.Authenticate(c),body));
        app.MapPost("/api/controllers/{id}/revoke", async (string id, HttpContext c, Identity auth, Rooms rooms) =>
            await rooms.RevokeController(await auth.Authenticate(c),id));
        app.MapPost("/api/rooms/{id}/device", async (string id, DeviceTeam team, HttpContext c,
            Identity auth, Rooms rooms) => await rooms.Bind(id,await auth.Authenticate(c),team,false));
        app.MapPost("/api/rooms/{id}/device/revoke", async (string id, DeviceTeam team, HttpContext c,
            Identity auth, Rooms rooms) => await rooms.Bind(id,await auth.Authenticate(c),team,true));
        app.MapGet("/api/device", (HttpContext c, Rooms rooms) => rooms.Device(c,null));
        app.MapPost("/api/device", (Press press, HttpContext c, Rooms rooms) => rooms.Device(c,press));
        app.MapPost("/api/generate", async (Generation input, HttpContext c, Identity auth, Rooms rooms) =>
        {
            var actor = await auth.Authenticate(c);
            return await rooms.Generate(actor,input.Game ?? "",input.Topic ?? "",input.Difficulty,input.Provider,c.RequestAborted);
        });
        app.MapGet("/api/cards", async (HttpContext c, Identity auth, NpgsqlDataSource pool) =>
        {
            var actor = await auth.Authenticate(c);
            await using var db = await pool.OpenConnectionAsync();
            return await db.Rows("SELECT data::text FROM cards WHERE owner_id=$1 ORDER BY created DESC",
                r=>JsonSerializer.Deserialize<Card>(r.GetString(0),Db.Json)!,actor.Id);
        });
        app.MapPost("/api/cards", async (JsonElement body, HttpContext c, Identity auth, NpgsqlDataSource pool) =>
        {
            var actor = await auth.Authenticate(c);
            Card card;
            try { card = CardService.ParseImport(body.GetRawText()); }
            catch (InvalidOperationException ex) { throw Fault.Invalid(ex.Message); }
            card.Id = Identity.Id();
            await using var db = await pool.OpenConnectionAsync();
            await using var tx = await db.BeginTransactionAsync();
            await db.Exec("SELECT id FROM accounts WHERE id=$1 FOR UPDATE",actor.Id);
            if (await db.Exec("""
                INSERT INTO cards(id,owner_id,data) SELECT $1,$2,$3::jsonb
                WHERE (SELECT count(*) FROM cards WHERE owner_id=$2)<500
                  AND (SELECT coalesce(sum(octet_length(data::text)),0) FROM cards WHERE owner_id=$2)<8388608
                """,card.Id,actor.Id,JsonSerializer.Serialize(card,Db.Json)) == 0)
                throw new Fault(429,"Limite carte raggiunto.");
            await tx.CommitAsync();
            return card;
        });
        app.MapDelete("/api/cards/{id}", async (string id, HttpContext c, Identity auth, NpgsqlDataSource pool) =>
        {
            var actor = await auth.Authenticate(c);
            await using var db = await pool.OpenConnectionAsync();
            if (await db.Exec("DELETE FROM cards WHERE id=$1 AND owner_id=$2",id,actor.Id)==0)
                throw Fault.Denied();
            return Results.NoContent();
        });
    }
}
