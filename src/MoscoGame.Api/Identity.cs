using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Npgsql;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MoscoGame.Api;

public record Actor(string Id, string Name, string Role, string RoomId, bool CanInvite = false, bool Persistent = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal string SessionKey { get; init; } = "";
}
public record Login(string Name, string Password, string? Invite = null);
public record DeleteAccount(string Password);
public record PairCode(string Code);
public record PairSecret(string Secret);

public sealed partial class Identity(NpgsqlDataSource pool, IConfiguration config)
{
    private readonly bool inviteOnly = config.GetValue("MOSCO_INVITE_ONLY",false);
    internal const string Cookie = "__Host-mosco";
    private static readonly PasswordHasher<string> Hasher = new(
        Options.Create(new PasswordHasherOptions { IterationCount = 220000 }));
    private static readonly Lazy<string> Dummy = new(() => Hasher.HashPassword("", Secret()));
    internal static string Secret() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    internal static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    internal static string Code() => RandomNumberGenerator.GetString("ABCDEFGHJKMNPQRSTUVWXYZ23456789", 8);
    internal static string Id() => Guid.NewGuid().ToString("N");
    internal static string Clean(string? code) => code?.Trim().ToUpperInvariant() ?? "";

    private async Task<Actor?> ReadSession(NpgsqlConnection db, string digest) =>
        (await db.Rows("""
            SELECT a.id, a.name, s.room_id, a.can_invite, s.guest_id, s.guest_name
            FROM sessions s LEFT JOIN accounts a ON a.id=s.user_id
            WHERE s.digest=$1 AND s.expires>now()
            """, r => !r.IsDBNull(0) ? new Actor(r.GetString(0),r.GetString(1),"user","",inviteOnly && r.GetBoolean(3))
                : !r.IsDBNull(4) ? new Actor(r.GetString(4),r.GetString(5),"guest",r.GetString(2))
                : new Actor("tv","TV","tv",r.GetString(2)),digest)).SingleOrDefault() ?? await ReadScreen(db,digest);

    public async Task<Actor> Authenticate(HttpContext ctx, bool allowTv = false, bool allowGuest = false)
    {
        if (!ctx.Request.Cookies.TryGetValue(Cookie, out var token)) throw Fault.Unauthorized();
        await using var db = await pool.OpenConnectionAsync();
        var digest = Hash(token);
        var user = await ReadSession(db,digest) ?? throw Fault.Unauthorized();
        RequestLimits.Session(ctx,digest);
        if (user.Role == "tv" && !allowTv || user.Role == "guest" && !allowGuest) throw Fault.Denied();
        if (user.Persistent && ctx.Request.Path == "/api/me" && !ctx.Response.HasStarted)
            await RefreshScreen(ctx,db,token,digest);
        return user with {SessionKey=digest};
    }

    internal static async Task Access(NpgsqlConnection db, Actor actor, string room)
    {
        if (actor.Role is "tv" or "guest" ? actor.RoomId != room :
            await db.Scalar("SELECT room_id FROM participants WHERE user_id=$1 AND room_id=$2",
                actor.Id,room) is null) throw Fault.Denied();
    }

    private static async Task<Actor> Issue(HttpContext ctx, NpgsqlConnection db, NpgsqlTransaction tx, Actor user)
    {
        var token = Secret();
        var tv = user.Role == "tv";
        var life = TimeSpan.FromHours(tv ? 12 : 24);
        if (user.Role == "guest")
            await db.Exec("""
                INSERT INTO sessions(digest,room_id,guest_id,guest_name,expires)
                VALUES($1,$2,$3,$4,now()+$5)
                """,Hash(token),user.RoomId,user.Id,user.Name,life);
        else if (tv)
            await db.Exec("INSERT INTO sessions(digest,room_id,expires) VALUES($1,$2,now()+$3)",
                Hash(token),user.RoomId,life);
        else
            await db.Exec("""
                INSERT INTO sessions(digest,user_id,expires) VALUES($1,$2,now()+$3)
                ON CONFLICT(user_id) WHERE user_id IS NOT NULL
                DO UPDATE SET digest=EXCLUDED.digest, expires=EXCLUDED.expires
                """,Hash(token),user.Id,life);
        await tx.CommitAsync();
        ctx.Response.Cookies.Append(Cookie, token, new CookieOptions
        {
            Path = "/", HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, MaxAge = life
        });
        return user;
    }

    private async Task<Actor> SignIn(HttpContext ctx, Login input, bool create)
    {
        var name = input.Name?.Trim().Normalize() ?? "";
        if (!Regex.IsMatch(name, @"\A[\p{L}\p{Nd}_. -]{3,32}\z") ||
            input.Password is not { Length: >= 12 and <= 128 })
            throw Fault.Invalid("Nome di 3–32 caratteri e password di 12–128 caratteri.");
        var key = name.ToUpperInvariant();
        await using var db = await pool.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        string id;
        var canInvite = false;
        if (create)
        {
            if (inviteOnly)
            {
                var code = Clean(input.Invite);
                if (code.Length != 32 || !code.All(char.IsAsciiHexDigit))
                    throw new Fault(403,"Serve un invito valido per registrarti.");
                // Consume atomically. Duplicate account or failed session rolls back the invitation.
                var role = await db.Scalar("""
                    DELETE FROM registration_invites WHERE digest=$1 AND expires>clock_timestamp()
                    RETURNING CASE WHEN manager THEN 'manager' ELSE 'player' END
                    """,Hash(code)) ?? throw new Fault(403,"Invito non valido, scaduto o già utilizzato.");
                canInvite = role == "manager";
            }
            id = Id();
            if (await db.Exec("""
                INSERT INTO accounts(id,name,normalized,hash,can_invite) VALUES($1,$2,$3,$4,$5)
                ON CONFLICT(normalized) DO NOTHING
                """,id,name,key,Hasher.HashPassword(key,input.Password),canInvite) == 0)
                throw new Fault(409,"Nome non disponibile.");
        }
        else
        {
            var account = (await db.Rows("SELECT id,name,hash,can_invite FROM accounts WHERE normalized=$1",
                r => new {Id=r.GetString(0), Name=r.GetString(1), Hash=r.GetString(2),Invite=r.GetBoolean(3)},key)).SingleOrDefault();
            var valid = Hasher.VerifyHashedPassword(key, account?.Hash ?? Dummy.Value, input.Password);
            if (valid == PasswordVerificationResult.Failed || account == null)
                throw new Fault(401,"Credenziali non valide.");
            (id, name) = (account.Id,account.Name);
            canInvite = inviteOnly && account.Invite;
        }
        return await Issue(ctx,db,tx,new Actor(id,name,"user","",canInvite));
    }

    private async Task<IResult> RemoveAccount(HttpContext ctx, DeleteAccount input)
    {
        var actor=await Authenticate(ctx);
        if (input.Password is not {Length: >=12 and <=128}) throw Fault.Invalid("Inserisci la password attuale.");
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        var credentials=(await db.Rows("SELECT normalized,hash FROM accounts WHERE id=$1 FOR UPDATE",
            r=>(Name:r.GetString(0),Hash:r.GetString(1)),actor.Id)).SingleOrDefault();
        if (credentials.Hash==null || Hasher.VerifyHashedPassword(credentials.Name,credentials.Hash,input.Password)
            == PasswordVerificationResult.Failed) throw Fault.Unauthorized();
        // Other owners' historical game state contains participant names and scores.
        if (await db.Scalar("SELECT room_id FROM participants WHERE user_id=$1 LIMIT 1",actor.Id)!=null ||
            await db.Scalar("SELECT id FROM rooms WHERE owner_id=$1 LIMIT 1",actor.Id)!=null)
            throw new Fault(409,"Elimina le tue partite e chiedi agli altri organizzatori di eliminare quelle a cui hai partecipato.");
        if (await db.Scalar("SELECT owner_id FROM chat_links WHERE owner_id=$1",actor.Id)!=null ||
            await db.Scalar("SELECT id FROM echo_remotes WHERE owner_id=$1 LIMIT 1",actor.Id)!=null)
            throw new Fault(409,"Revoca prima ChatGPT ed Echo; elimina anche le sessioni dei servizi esterni dai rispettivi account.");
        await db.Exec("DELETE FROM sessions WHERE user_id=$1",actor.Id);
        await db.Exec("DELETE FROM cards WHERE owner_id=$1",actor.Id);
        await db.Exec("DELETE FROM generation_usage WHERE account_id=$1",actor.Id);
        if (await db.Exec("DELETE FROM accounts WHERE id=$1",actor.Id)!=1) throw Fault.Denied();
        await tx.CommitAsync();
        ctx.Response.Cookies.Delete(Cookie,new CookieOptions {Path="/",Secure=true,HttpOnly=true});
        return Results.NoContent();
    }

    public static void Map(WebApplication app)
    {
        MapScreens(app);
        app.MapGet("/api/registration", (Identity auth) => new { auth.inviteOnly });
        app.MapPost("/api/invites", async (HttpContext c, Identity auth, NpgsqlDataSource pool) =>
        {
            var actor = await auth.Authenticate(c);
            if (!actor.CanInvite) throw Fault.Denied();
            var token = RandomNumberGenerator.GetHexString(32);
            await using var db = await pool.OpenConnectionAsync();
            await using var tx = await db.BeginTransactionAsync();
            await db.Exec("SELECT id FROM accounts WHERE id=$1 FOR UPDATE",actor.Id);
            if (await db.Exec("""
                INSERT INTO registration_invites(digest,issuer)
                SELECT $1,$2 WHERE (SELECT count(*) FROM registration_invites WHERE issuer=$2 AND expires>now())<100
                """,Hash(token),actor.Id) == 0)
                throw new Fault(429,"Limite di 100 inviti attivi raggiunto.");
            await tx.CommitAsync();
            return new {token};
        });
        app.MapPost("/api/invites/revoke", async (HttpContext c, Identity auth, NpgsqlDataSource pool) =>
        {
            var actor = await auth.Authenticate(c);
            if (!actor.CanInvite) throw Fault.Denied();
            await using var db = await pool.OpenConnectionAsync();
            return new {count=await db.Exec("DELETE FROM registration_invites WHERE issuer=$1",actor.Id)};
        });
        app.MapPost("/api/register", (HttpContext c, Login body, Identity auth) => auth.SignIn(c,body,true));
        app.MapPost("/api/login", (HttpContext c, Login body, Identity auth) => auth.SignIn(c,body,false));
        app.MapPost("/api/seat/code", (HttpContext c,Identity auth) => auth.MakeSeatCode(c));
        app.MapPost("/api/seat/recover", (HttpContext c,PairCode input,Identity auth) => auth.RecoverSeat(c,input));
        app.MapPost("/api/guest", (HttpContext c, GuestLogin body, Identity auth) => auth.JoinGuest(c,body));
        app.MapPost("/api/account/delete", (HttpContext c, DeleteAccount body, Identity auth) => auth.RemoveAccount(c,body));
        app.MapGet("/api/me", (HttpContext c, Identity auth) => auth.Authenticate(c,allowTv:true,allowGuest:true));
        app.MapPost("/api/logout", async (HttpContext c, NpgsqlDataSource pool, Rooms rooms) =>
        {
            await using var db = await pool.OpenConnectionAsync();
            if (c.Request.Cookies.TryGetValue(Cookie,out var raw))
            {
                var digest = Hash(raw);
                if (await db.Exec("DELETE FROM screens WHERE digest=$1",digest) == 0)
                    await rooms.SignOut(db,digest);
            }
            c.Response.Cookies.Delete(Cookie,new CookieOptions { Path="/", Secure=true, HttpOnly=true });
            return Results.Ok(new { });
        });
        app.MapPost("/api/tv/pair", async (NpgsqlDataSource pool) =>
        {
            var secret = Secret();
            var code = Code();
            await using var db = await pool.OpenConnectionAsync();
            await db.Exec("INSERT INTO pairing(digest,code) VALUES ($1,$2)",Hash(secret),code);
            return new { code, secret };
        });
        app.MapPost("/api/rooms/{id}/pair", async (string id, PairCode input, HttpContext c,
            Identity auth, NpgsqlDataSource pool) =>
        {
            var actor = await auth.Authenticate(c);
            await using var db = await pool.OpenConnectionAsync();
            await using var tx = await db.BeginTransactionAsync();
            await CheckScreenTarget(db,actor,id);
            if (await db.Exec("""
                UPDATE pairing SET room_id=$1 WHERE code=$2 AND room_id IS NULL AND screen_id IS NULL AND expires>clock_timestamp()
                """,id,Clean(input.Code)) != 1) throw Fault.Invalid("Codice TV scaduto o inesistente.");
            await tx.CommitAsync();
            return Results.Ok(new { });
        });
        app.MapPost("/api/tv/check", async Task<IResult> (PairSecret input, HttpContext c, NpgsqlDataSource pool) =>
        {
            await using var db = await pool.OpenConnectionAsync();
            await using var tx = await db.BeginTransactionAsync();
            var digest = Hash(input.Secret ?? "");
            var screen = await ClaimScreen(c,db,tx,digest);
            if (screen != null) return Results.Ok(screen);
            var id = await db.Scalar("""
                DELETE FROM pairing WHERE digest=$1 AND room_id IS NOT NULL AND expires>now()
                RETURNING room_id
                """,digest);
            if (id != null) return Results.Ok(await Issue(c,db,tx,new Actor("tv","TV","tv",id)));
            if (await db.Scalar("SELECT digest FROM pairing WHERE digest=$1 AND expires>now()",digest) is null)
                throw new Fault(410,"Codice scaduto. Avvia un nuovo abbinamento.");
            return Results.Json(new { }, statusCode:202);
        });
    }

    internal static async Task RequireDeviceTarget(NpgsqlConnection db, string id, Actor actor)
    {
        if (await db.Scalar("SELECT owner_id FROM rooms WHERE id=$1 AND NOT lab",id) != actor.Id) throw Fault.Denied();
    }

    public static async Task RequireOwner(NpgsqlConnection db, string id, Actor actor)
    {
        if (await db.Scalar("SELECT owner_id FROM rooms WHERE id=$1",id) != actor.Id) throw Fault.Denied();
    }
}
