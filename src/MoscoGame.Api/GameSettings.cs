using MoscoGame.Core;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private static void MapGameSettings(WebApplication app)
    {
        app.MapGet("/api/game-settings", async (HttpContext ctx, Identity auth, Rooms rooms) =>
            await rooms.ReadGameSettings(await auth.Authenticate(ctx)));
        app.MapPost("/api/game-settings", async (HttpContext ctx, Identity auth, Rooms rooms, GameSettings settings) =>
            await rooms.SaveGameSettings(await auth.Authenticate(ctx), settings));
    }

    private async Task<GameSettings> ReadGameSettings(Actor owner)
    {
        await using var db = await pool.OpenConnectionAsync();
        var raw = await db.Scalar("SELECT game_settings::text FROM accounts WHERE id=$1", owner.Id);
        return raw is null
            ? new(new(), Engine.Create("defaults", "Regole", owner.Id).Policies, [], [])
            : JsonSerializer.Deserialize<GameSettings>(raw, Db.Json)!;
    }

    private async Task<GameSettings> SaveGameSettings(Actor owner, GameSettings input)
    {
        var validated = Engine.Create("defaults", "Regole", owner.Id);
        try { Engine.ApplyGameSettings(validated, input); }
        catch (InvalidOperationException ex) { throw Fault.Invalid(ex.Message); }
        var saved = input with { Trials = validated.Trials, Revision = input.Revision + 1 };
        await using var db = await pool.OpenConnectionAsync();
        if (await db.Exec("""
            UPDATE accounts SET game_settings=$2::jsonb
            WHERE id=$1 AND coalesce((game_settings->>'revision')::bigint,0)=$3
            """, owner.Id, JsonSerializer.Serialize(saved, Db.Json), input.Revision) != 1)
            throw new Fault(409, "La configurazione è stata modificata altrove. Ricarica la pagina prima di salvare.");
        return saved;
    }
}
