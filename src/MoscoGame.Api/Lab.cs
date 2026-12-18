using Microsoft.AspNetCore.SignalR;
using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public record LabTeam(string Name, string[] Players);
public record LabSetup(string Name, LabTeam[] Teams, int Televisions);
public record LabConnection(bool? Online);

public sealed partial class Rooms
{
    private sealed record Seat(string Id, string Name, bool Television, bool Online=true);

    private static void MapLabs(WebApplication app)
    {
        app.MapPost("/api/labs", async (LabSetup setup, HttpContext ctx, Identity auth, Rooms rooms) =>
            await rooms.CreateLab(setup,await auth.Authenticate(ctx)));
        app.MapGet("/api/labs/{id}", async (string id, HttpContext ctx, Identity auth, Rooms rooms) =>
            await rooms.ReadLab(id,await auth.Authenticate(ctx)));
        var seats=app.MapGroup("/api/labs/{id}/seats/{seat}");
        seats.MapGet("", async (string id, string seat, HttpContext ctx, Identity auth, Rooms rooms) =>
            await rooms.View(id,await auth.Authenticate(ctx),seat));
        seats.MapPost("/moves", async (string id, string seat, JsonElement body, HttpContext ctx, Identity auth, Rooms rooms) =>
        {
            var owner=await auth.Authenticate(ctx);
            await rooms.Move(id,owner,body,ctx.RequestAborted,seat);
            return await rooms.View(id,owner,seat);
        });
        seats.MapPost("/connection", async (string id, string seat, LabConnection change, HttpContext ctx, Identity auth, Rooms rooms) =>
            await rooms.ChangeConnection(id,seat,change,await auth.Authenticate(ctx)));
    }

    private async Task<object> CreateLab(LabSetup setup, Actor owner)
    {
        if (setup.Teams is not {Length: >=2 and <=6} || setup.Televisions is <0 or >2)
            throw Fault.Invalid("Scegli da 2 a 6 squadre e da 0 a 2 TV.");
        var m=NewRoom(setup.Name,owner);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase) {owner.Name};
        var seats=new List<Seat>();
        var now=DateTimeOffset.UtcNow;
        try
        {
            foreach (var team in setup.Teams)
            {
                if (team?.Players is not {Length: >=1 and <=4})
                    throw Fault.Invalid("Scegli da 1 a 4 giocatori per squadra.");
                Engine.Apply(m,owner.Id,owner.Name,new Move {Type="team",Value=team.Name?.Normalize() ?? ""},now);
                var join=new Move {Type="join",TeamId=m.Teams[^1].Id};
                foreach (var player in team.Players)
                {
                    var name=Identity.GuestName(player);
                    if (!names.Add(name))
                        throw Fault.Invalid("Usa nomi diversi per tutti i giocatori e per l’organizzatore.");
                    var seat=new Seat(Identity.Id(),name,false);
                    Engine.Apply(m,seat.Id,seat.Name,join,now);
                    seats.Add(seat);
                }
            }
        }
        catch (InvalidOperationException ex) { throw Fault.Invalid(ex.Message); }
        for (var i=1;i<=setup.Televisions;i++) seats.Add(new Seat(Identity.Id(),$"TV {i}",true));

        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        await InsertRoom(db,m,true);
        await db.Exec("""
            INSERT INTO lab_seats(room_id,id,ordinal,name,television)
            SELECT $1,id,ordinality::int,name,television
            FROM unnest($2::text[], $3::text[], $4::boolean[]) WITH ORDINALITY AS s(id,name,television,ordinality)
            """,m.Id,seats.Select(s=>s.Id).ToArray(),seats.Select(s=>s.Name).ToArray(),seats.Select(s=>s.Television).ToArray());
        await tx.CommitAsync();
        return LabDetails(m,seats);
    }

    // IDs in a URL are public selectors. Recheck the live owner session every time,
    // including after acquiring the room lock for a move or a connection change.
    private static async Task<Actor> ResolveSeat(NpgsqlConnection db, string id, string seat, Actor owner)
    {
        var row=(await db.Rows("""
            SELECT s.name,s.television,s.online FROM lab_seats s
            JOIN rooms r ON r.id=s.room_id
            JOIN sessions a ON a.user_id=r.owner_id
            WHERE r.lab AND r.id=$1 AND s.id=$2 AND r.owner_id=$3 AND a.digest=$4 AND a.expires>clock_timestamp()
            """,r=>new Seat(seat,r.GetString(0),r.GetBoolean(1),r.GetBoolean(2)),
            id,seat,owner.Id,owner.SessionKey)).SingleOrDefault() ?? throw Fault.Denied();
        if (!row.Online) throw new Fault(423,"Postazione scollegata dal laboratorio.");
        return row.Television ? new Actor("tv",row.Name,"tv",id) : new Actor(row.Id,row.Name,"guest",id);
    }

    private static async Task<Match> LoadLab(NpgsqlConnection db,string id,Actor owner,bool locked)
    {
        var state=await db.Scalar("""
            SELECT state::text FROM rooms r WHERE id=$1 AND lab AND owner_id=$2 AND schema_version=1
            AND EXISTS (SELECT 1 FROM sessions WHERE user_id=r.owner_id AND digest=$3 AND expires>clock_timestamp())
            """ + (locked ? " FOR UPDATE" : ""),id,owner.Id,owner.SessionKey) ?? throw Fault.Denied();
        return JsonSerializer.Deserialize<Match>(state,Db.Json)!;
    }

    private static async Task<List<Seat>> ReadSeats(NpgsqlConnection db, string id) =>
        await db.Rows("""
            SELECT id,name,television,online FROM lab_seats WHERE room_id=$1 ORDER BY ordinal
            """,r=>new Seat(r.GetString(0),r.GetString(1),r.GetBoolean(2),r.GetBoolean(3)),id);

    private static object LabDetails(Match m, List<Seat> seats) => new
    {
        m.Id,m.Name,m.Phase,m.Revision,
        seats=seats.Select(s=>
        {
            var member=m.Members.Find(p=>p.Id==s.Id);
            var team=m.Teams.Find(t=>t.Id==member?.TeamId);
            return new {s.Id,s.Name,role=s.Television ? "tv" : "guest",teamId=team?.Id ?? "",
                teamName=team?.Name ?? "",official=team?.OfficialId==s.Id,s.Online};
        }).ToArray()
    };

    private async Task<object> ReadLab(string id, Actor owner)
    {
        await using var db=await pool.OpenConnectionAsync();
        var m=await LoadLab(db,id,owner,false);
        return LabDetails(m,await ReadSeats(db,id));
    }

    private async Task<object> ChangeConnection(string id, string seat, LabConnection change, Actor owner)
    {
        if (change.Online is not bool online) throw Fault.Invalid("Indica lo stato della postazione.");
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        var m=await LoadLab(db,id,owner,true);
        if (await db.Exec("""
            UPDATE lab_seats SET online=$3 WHERE room_id=$1 AND id=$2
            AND EXISTS (SELECT 1 FROM sessions WHERE user_id=$4 AND digest=$5 AND expires>clock_timestamp())
            """,id,seat,online,owner.Id,owner.SessionKey)!=1)
            throw Fault.Denied();
        var seats=await ReadSeats(db,id);
        await tx.CommitAsync();
        // Connectivity is independent of the command revision and must not invalidate pending moves.
        try { await hub.Clients.Group(id).SendAsync("Changed",m.Revision); }
        catch (Exception ex) { logger.LogWarning(ex,"Notifica laboratorio non recapitata, recupero via GET."); }
        return LabDetails(m,seats);
    }
}
