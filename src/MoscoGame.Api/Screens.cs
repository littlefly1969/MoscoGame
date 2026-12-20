using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Identity
{
    private record ScreenRegistration(string Code, string Name, string? RoomId);
    private record ScreenRoom(string RoomId);

    private static Actor Screen(string name, string room) => new("tv",name,"tv",room,Persistent:true);

    private static async Task<Actor?> ReadScreen(NpgsqlConnection db, string digest) =>
        (await db.Rows("SELECT name,coalesce(room_id,'') FROM screens WHERE digest=$1",
            r=>Screen(r.GetString(0),r.GetString(1)),digest)).SingleOrDefault();

    private static void RememberScreen(HttpContext ctx, string token) =>
        ctx.Response.Cookies.Append(Cookie,token,new CookieOptions
        {
            Path="/", HttpOnly=true, Secure=true, SameSite=SameSiteMode.Strict, MaxAge=TimeSpan.FromDays(365)
        });

    // The device registration has no expiry. Renew the browser's finite cookie on use.
    private static async Task RefreshScreen(HttpContext ctx, NpgsqlConnection db, string token, string digest)
    {
        if (await db.Exec("""
            UPDATE screens SET last_seen=now() WHERE digest=$1 AND last_seen<now()-interval '30 seconds'
            """,digest) == 1) RememberScreen(ctx,token);
    }

    private static async Task<Actor?> ClaimScreen(HttpContext ctx, NpgsqlConnection db,
        NpgsqlTransaction tx, string digest)
    {
        // Lock the screen before consuming its pairing, in the same order as revocation.
        var id = await db.Scalar("""
            SELECT s.id FROM screens s JOIN pairing p ON p.screen_id=s.id
            WHERE p.digest=$1 AND p.expires>now() AND s.digest IS NULL FOR UPDATE OF s
            """,digest);
        if (id == null) return null;
        if (await db.Exec("DELETE FROM pairing WHERE digest=$1 AND screen_id=$2 AND expires>clock_timestamp()",
            digest,id) != 1) throw new Fault(410,"Codice scaduto. Avvia un nuovo abbinamento.");
        var token = Secret();
        var screen = (await db.Rows("""
            UPDATE screens SET digest=$2,last_seen=now() WHERE id=$1 RETURNING name,coalesce(room_id,'')
            """,r=>Screen(r.GetString(0),r.GetString(1)),id,Hash(token))).Single();
        await tx.CommitAsync();
        RememberScreen(ctx,token);
        return screen;
    }

    // Both kinds of TV can watch a lab. Input devices still require a non-lab room.
    private static async Task CheckScreenTarget(NpgsqlConnection db, Actor owner, string room)
    {
        if (await db.Scalar("""
            SELECT id FROM rooms WHERE id=$1 AND owner_id=$2 AND state->>'phase'<>'finished' FOR SHARE
            """,room,owner.Id) == null) throw Fault.Denied();
    }

    private static void MapScreens(WebApplication app)
    {
        app.MapGet("/api/screens", async (Identity auth, HttpContext ctx, NpgsqlDataSource pool) =>
        {
            var owner = await auth.Authenticate(ctx);
            await using var db = await pool.OpenConnectionAsync();
            return await db.Rows("""
                SELECT s.id,s.name,coalesce(s.room_id,''),coalesce(r.state->>'name',''),
                       coalesce(r.state->>'phase'='finished',false),s.digest IS NULL,
                       coalesce(s.last_seen>now()-interval '60 seconds',false)
                FROM screens s LEFT JOIN rooms r ON r.id=s.room_id
                WHERE s.owner_id=$1 AND (s.digest IS NOT NULL OR
                    EXISTS (SELECT 1 FROM pairing WHERE screen_id=s.id AND expires>now()))
                ORDER BY s.name
                """,r=>new {id=r.GetString(0),name=r.GetString(1),roomId=r.GetString(2),
                    roomName=r.GetString(3),finished=r.GetBoolean(4),pending=r.GetBoolean(5),
                    online=r.GetBoolean(6)},owner.Id);
        });
        app.MapPost("/api/screens", async (ScreenRegistration input, Identity auth, HttpContext ctx, NpgsqlDataSource pool) =>
        {
            var owner = await auth.Authenticate(ctx);
            var name = input.Name?.Trim() ?? "";
            if (name.Length is < 1 or > 32 || name.Any(char.IsControl))
                throw Fault.Invalid("Nome TV di 1–32 caratteri.");
            await using var db = await pool.OpenConnectionAsync();
            await using var tx = await db.BeginTransactionAsync();
            await db.Exec("SELECT id FROM accounts WHERE id=$1 FOR UPDATE",owner.Id);
            if (!string.IsNullOrEmpty(input.RoomId)) await CheckScreenTarget(db,owner,input.RoomId);
            await db.Exec("""
                DELETE FROM screens s WHERE s.owner_id=$1 AND s.digest IS NULL AND
                NOT EXISTS (SELECT 1 FROM pairing WHERE screen_id=s.id AND expires>now())
                """,owner.Id);
            var id = Id();
            if (await db.Exec("""
                INSERT INTO screens(id,owner_id,name,room_id)
                SELECT $1,$2,$3,nullif($4,'') WHERE (SELECT count(*) FROM screens WHERE owner_id=$2)<32
                ON CONFLICT DO NOTHING
                """,id,owner.Id,name,input.RoomId ?? "") != 1)
                throw new Fault(409,"Nome già usato o limite di 32 TV raggiunto.");
            if (await db.Exec("""
                UPDATE pairing SET screen_id=$1 WHERE code=$2 AND screen_id IS NULL
                    AND room_id IS NULL AND expires>clock_timestamp()
                """,id,Clean(input.Code)) != 1)
                throw Fault.Invalid("Codice TV scaduto o inesistente.");
            await tx.CommitAsync();
            return new {id};
        });
        app.MapPost("/api/screens/{id}/assign", async (string id, ScreenRoom input,
            Identity auth, HttpContext ctx, NpgsqlDataSource pool) =>
        {
            var owner = await auth.Authenticate(ctx);
            await using var db = await pool.OpenConnectionAsync();
            await using var tx = await db.BeginTransactionAsync();
            await CheckScreenTarget(db,owner,input.RoomId ?? "");
            // Keep the final score on TV until detached or assigned to the next party.
            if (await db.Exec("""
                UPDATE screens s SET room_id=$1 WHERE id=$2 AND owner_id=$3 AND
                  (room_id IS NULL OR EXISTS (SELECT 1 FROM rooms r
                    WHERE r.id=s.room_id AND r.state->>'phase'='finished'))
                """,input.RoomId!,id,owner.Id) != 1) throw Fault.Stale();
            await tx.CommitAsync();
            return new {assigned=true};
        });
        app.MapPost("/api/screens/{id}/release", async (string id, ScreenRoom input,
            Identity auth, HttpContext ctx, NpgsqlDataSource pool) =>
        {
            var owner = await auth.Authenticate(ctx);
            await using var db = await pool.OpenConnectionAsync();
            if (await db.Exec("UPDATE screens SET room_id=NULL WHERE id=$1 AND owner_id=$2 AND room_id=$3",
                id,owner.Id,input.RoomId ?? "") != 1) throw Fault.Stale();
            return new {released=true};
        });
        app.MapPost("/api/screens/{id}/revoke", async (string id, Identity auth, HttpContext ctx, NpgsqlDataSource pool) =>
        {
            var owner = await auth.Authenticate(ctx);
            await using var db = await pool.OpenConnectionAsync();
            if (await db.Exec("DELETE FROM screens WHERE id=$1 AND owner_id=$2",id,owner.Id) != 1)
                throw Fault.Denied();
            return new {revoked=true};
        });
    }
}
