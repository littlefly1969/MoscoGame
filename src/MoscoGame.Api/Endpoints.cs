using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public record Generation(string Game, string Topic, int? Difficulty, string? Provider = null, PartyProfile? Profile = null);

public sealed partial class Rooms
{
    public static void Map(WebApplication app)
    {
        MapGameSettings(app);
        MapDecks(app);
        MapPortraits(app);
        MapLabs(app);
        app.MapGet("/api/chat/settings", async (HttpContext c, Identity auth, Rooms rooms) =>
            await rooms.Preferences(await auth.Authenticate(c),null));
        app.MapPost("/api/chat/settings", async (SettingsChange input, HttpContext c, Identity auth, Rooms rooms) =>
            await rooms.Preferences(await auth.Authenticate(c),input));
        app.MapGet("/api/rooms", async (HttpContext c, Identity auth, Rooms rooms) =>
            await rooms.List(await auth.Authenticate(c)));
        app.MapDelete("/api/rooms/{id}", async (string id, long revision, HttpContext c, Identity auth, Rooms rooms) =>
        {
            await rooms.DeleteRoom(id,revision,await auth.Authenticate(c));
            return Results.NoContent();
        });
        app.MapPost("/api/rooms", async (RoomName body, HttpContext c, Identity auth, Rooms rooms) =>
            await rooms.Create(body,await auth.Authenticate(c)));
        app.MapPost("/api/enter", async (PairCode body, HttpContext c, Identity auth, Rooms rooms) =>
            await rooms.Enter(body,await auth.Authenticate(c)));
        app.MapGet("/api/rooms/{id}", async (string id, HttpContext c, Identity auth, Rooms rooms) =>
            await rooms.View(id,await auth.Authenticate(c,allowTv:true,allowGuest:true)));
        app.MapPost("/api/rooms/{id}/performer", async (string id, PerformerRequest body, HttpContext c,
            Identity auth, Rooms rooms) => await rooms.Performer(id,await auth.Authenticate(c),body));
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
            return await rooms.Preview(actor,input,c.RequestAborted);
        });
        app.MapGet("/api/cards", async (HttpContext c, Identity auth, NpgsqlDataSource pool) =>
        {
            var actor = await auth.Authenticate(c);
            await using var db = await pool.OpenConnectionAsync();
            return await db.Rows("SELECT data::text FROM cards WHERE owner_id=$1 AND active AND data->>'game'=ANY($2) ORDER BY created DESC",
                r=>JsonSerializer.Deserialize<Card>(r.GetString(0),Db.Json)!,actor.Id,Games);
        });
        app.MapPost("/api/cards", async (JsonElement body,string? deck,HttpContext c,Identity auth,Rooms rooms)=>
            (await rooms.ImportCards(await auth.Authenticate(c),null,new(deck??"Carte importate",[body])))[0]);
        app.MapDelete("/api/cards/{id}", async (string id, HttpContext c, Identity auth, NpgsqlDataSource pool) =>
        {
            var actor = await auth.Authenticate(c);
            await using var db = await pool.OpenConnectionAsync();
            if (await db.Exec("DELETE FROM cards WHERE id=$1 AND owner_id=$2 AND data->>'game'=ANY($3)",id,actor.Id,Games)==0)
                throw Fault.Denied();
            return Results.NoContent();
        });
    }
}
