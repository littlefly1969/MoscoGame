using MoscoGame.Core;
using MoscoGame.Cards;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public record Generation(string Game, string Topic);

public sealed partial class Rooms
{
    private async Task<Card> Generate(Actor actor, string game, string topic, CancellationToken ct)
    {
        var allowed = (config["MOSCO_AI_ALLOWED_IDS"] ?? "").Split(',',StringSplitOptions.TrimEntries);
        if (!allowed.Contains(actor.Id)) throw new Fault(403,"Generazione AI non abilitata per questo account.");
        try { return await cards.GenerateAsync(game,topic,ct); }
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
            await rooms.View(id,await auth.Authenticate(c,true)));
        app.MapPost("/api/rooms/{id}/moves", async (string id, JsonElement body, HttpContext c,
            Identity auth, Rooms rooms) =>
        {
            var actor = await auth.Authenticate(c);
            await rooms.Move(id,actor,body,c.RequestAborted);
            return await rooms.View(id,actor);
        });
        app.MapPost("/api/rooms/{id}/device", async (string id, DeviceTeam team, HttpContext c,
            Identity auth, Rooms rooms) => await rooms.Bind(id,await auth.Authenticate(c),team,false));
        app.MapPost("/api/rooms/{id}/device/revoke", async (string id, DeviceTeam team, HttpContext c,
            Identity auth, Rooms rooms) => await rooms.Bind(id,await auth.Authenticate(c),team,true));
        app.MapGet("/api/device", (HttpContext c, Rooms rooms) => rooms.Device(c,null));
        app.MapPost("/api/device", (Press press, HttpContext c, Rooms rooms) => rooms.Device(c,press));
        app.MapPost("/api/generate", async (Generation input, HttpContext c, Identity auth, Rooms rooms) =>
        {
            var actor = await auth.Authenticate(c);
            return await rooms.Generate(actor,input.Game ?? "",input.Topic ?? "",c.RequestAborted);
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
