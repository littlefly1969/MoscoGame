using MoscoGame.Core;
using Npgsql;
using System.Text.RegularExpressions;

namespace MoscoGame.Api;

public record GuestLogin(string Code, string Name);

public sealed partial class Identity
{
    internal static string GuestName(string? value)
    {
        var name = value?.Trim().Normalize() ?? "";
        if (!Regex.IsMatch(name, @"\A[\p{L}\p{Nd}_. -]{2,32}\z") || !name.Any(char.IsLetterOrDigit))
            throw Fault.Invalid("Scegli un soprannome di 2–32 caratteri, con lettere o numeri.");
        return name;
    }

    private async Task<Actor> JoinGuest(HttpContext ctx, GuestLogin input)
    {
        var name = GuestName(input.Name);
        var code = Clean(input.Code);
        await using var db = await pool.OpenConnectionAsync();
        if (ctx.Request.Cookies.TryGetValue(Cookie,out var raw) && await ReadSession(db,Hash(raw)) is { } current)
        {
            // A retry can recover the same seat, never another player's seat by nickname.
            if (current.Role == "guest" && current.Name == name &&
                await db.Scalar("SELECT id FROM rooms WHERE id=$1 AND code=$2",current.RoomId,code) != null)
                return current;
            throw new Fault(409,"Hai già una sessione attiva. Esci prima di entrare come ospite.");
        }

        await using var tx = await db.BeginTransactionAsync();
        var room = await Admit(db,code,name);
        return await Issue(ctx,db,tx,new Actor("g"+Id(),name,"guest",room));
    }

    // Both account and guest admission hold the room lock up to commit. This serializes
    // competing nicknames with one another and with the start of the first round.
    internal static async Task<string> Admit(NpgsqlConnection db, string? code, string name, string? account = null)
    {
        var room = await db.Scalar("""
            SELECT id FROM rooms WHERE code=$1 AND NOT lab AND state->>'phase'='lobby' FOR UPDATE
            """,Clean(code)) ?? throw new Fault(404,"Codice non valido o partita già iniziata.");
        await CheckRoster(db,room,name,account,needsSeat:account is null);
        return room;
    }

    // Called with the room locked. Guests reserve a seat on entry, accounts
    // only on joining a team. Both reserve their names even before choosing one.
    internal static async Task CheckRoster(NpgsqlConnection db,string room,string name,
        string? existingId=null,bool needsSeat=true)
    {
        var people = await db.Rows("""
            SELECT a.id, a.name, false FROM participants p JOIN accounts a ON p.user_id=a.id WHERE p.room_id=$1
            UNION ALL
            SELECT guest_id, guest_name, true FROM sessions
                WHERE room_id=$1 AND guest_id IS NOT NULL AND expires>now()
            UNION ALL
            SELECT m->>'id', m->>'name', true FROM rooms, jsonb_array_elements(state->'members') m WHERE id=$1
            """,r=>(Id:r.GetString(0),Name:r.GetString(1),Seat:r.GetBoolean(2)),room);
        if (people.Any(p=>p.Id!=existingId && string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase)))
            throw new Fault(409,"Nome già utilizzato in questa partita.");
        if (needsSeat && people.Where(p=>p.Seat && p.Id!=existingId).Select(p=>p.Id).Distinct().Count() >= Engine.MaxMembers)
            throw new Fault(409,"La partita è al completo.");
    }
}

public sealed partial class Rooms
{
    internal async Task SignOut(NpgsqlConnection db,string digest)
    {
        await using var tx = await db.BeginTransactionAsync();
        var session = (await db.Rows("""
            SELECT room_id,guest_id FROM sessions WHERE digest=$1 AND guest_id IS NOT NULL
            """,r=>new {Room=r.GetString(0),Guest=r.GetString(1)},digest)).SingleOrDefault();
        if (session != null && await db.Scalar("""
            SELECT id FROM rooms WHERE id=$1 AND (state->>'phase'='lobby'
                OR (state->>'phase'='suspended' AND state->>'suspendedPhase'='lobby')) FOR UPDATE
            """,session.Room) != null)
        {
            // In the lobby free the nickname and the official position. During play
            // retain the seat and any turn history when the participant signs out.
            var match = await Load(db,session.Room,false);
            if (match.Members.RemoveAll(m=>m.Id == session.Guest)>0)
            {
                var team = match.Teams.Find(t=>t.OfficialId == session.Guest);
                if (team != null)
                    team.OfficialId = match.Members.Find(m=>m.TeamId == team.Id && !m.Offline && !m.Absent)?.Id ?? "";
                await db.Exec("DELETE FROM seat_codes WHERE guest_id=$1",session.Guest);
                await db.Exec("DELETE FROM sessions WHERE digest=$1",digest);
                await Commit(db,tx,match,session.Guest,"leave",Identity.Id());
                return;
            }
        }
        await db.Exec("DELETE FROM sessions WHERE digest=$1",digest);
        await tx.CommitAsync();
    }
}
