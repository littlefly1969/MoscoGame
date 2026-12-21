using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    internal async Task<object> RegisterController(Actor actor, ControllerName body)
    {
        var name = body.Name?.Trim() ?? "";
        if (name.Length is < 1 or > 32 || name.Any(char.IsControl))
            throw Fault.Invalid("Nome pulsante di 1–32 caratteri.");
        var id = Identity.Id();
        var token = Identity.Secret();
        await using var db = await pool.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        await db.Exec("SELECT id FROM accounts WHERE id=$1 FOR UPDATE",actor.Id);
        if (await db.Exec("""
            INSERT INTO controllers(id,owner_id,name,digest)
            SELECT $1,$2,$3,$4 WHERE (SELECT count(*) FROM controllers WHERE owner_id=$2)<32
            ON CONFLICT DO NOTHING
            """,id,actor.Id,name,Identity.Hash(token)) != 1)
            throw new Fault(409,"Nome già usato o limite di 32 pulsanti raggiunto.");
        await tx.CommitAsync();
        return new {id,token};
    }

    internal async Task<object> RevokeController(Actor actor, string id)
    {
        await using var db = await pool.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        // Lock order for administrative writes is always controller, then room.
        if (await db.Scalar("SELECT id FROM controllers WHERE id=$1 AND owner_id=$2 FOR UPDATE",
            id,actor.Id) == null) throw Fault.Denied();
        var room = await db.Scalar("SELECT room_id FROM devices WHERE controller_id=$1",id);
        var m = room == null ? null : await Load(db,room,true);
        await db.Exec("DELETE FROM controllers WHERE id=$1 AND owner_id=$2",id,actor.Id);
        if (m != null) await Commit(db,tx,m,actor.Id,"controller-revoked",Identity.Id());
        else await tx.CommitAsync();
        return new {revoked=true};
    }

    internal async Task<object> Bind(string id, Actor actor, DeviceTeam team, bool revoke)
    {
        await using var db = await pool.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        await Identity.RequireDeviceTarget(db,id,actor);
        var digest = team.ControllerId == null ? null : await db.Scalar(
            "SELECT digest FROM controllers WHERE id=$1 AND owner_id=$2 FOR UPDATE",
            team.ControllerId,actor.Id) ?? throw Fault.Denied();
        var m = await Load(db,id,true);
        if (m.Phase=="finished" || !m.Teams.Any(t=>t.Id==team.TeamId))
            throw Fault.Invalid("Partita conclusa o squadra sconosciuta.");
        var token = "";
        if (revoke)
        {
            if (await db.Exec("""
                DELETE FROM devices WHERE room_id=$1 AND team_id=$2
                  AND controller_id IS NOT DISTINCT FROM $3::text
                """,id,team.TeamId,(object?)team.ControllerId ?? DBNull.Value) == 0) throw Fault.Stale();
        }
        else if (digest != null)
        {
            await db.Exec("DELETE FROM devices WHERE room_id=$1 AND team_id=$2 AND expires<=now()",id,team.TeamId);
            if (await db.Exec("""
                INSERT INTO devices(digest,room_id,team_id,expires,controller_id,binding_id)
                VALUES($1,$2,$3,'infinity',$4,$5) ON CONFLICT DO NOTHING
                """,digest,id,team.TeamId,team.ControllerId!,Identity.Id()) != 1)
                throw new Fault(409,"Squadra o pulsante già associato. Scollegalo prima di riassegnarlo.");
        }
        else
        {
            // Compatibility with older clients. Never displace a registered controller.
            token = Identity.Secret();
            if (await db.Exec("""
                INSERT INTO devices(digest,room_id,team_id) VALUES($1,$2,$3)
                ON CONFLICT (room_id,team_id) DO UPDATE SET digest=EXCLUDED.digest,expires=EXCLUDED.expires
                WHERE devices.controller_id IS NULL
                """,Identity.Hash(token),id,team.TeamId) != 1) throw Fault.Stale();
        }
        await Commit(db,tx,m,actor.Id,revoke ? "device-revoked" : "device-assigned",Identity.Id());
        return new {token};
    }

    private static DeviceStatus Status(Match m, Team team, DateTimeOffset now, string binding)
    {
        var v = Engine.View(m,team.OfficialId,now);
        var won = v.AnswerTeamId == team.Id && v.Phase is "musicPause" or "answering" or "verdict";
        // The performer can use a personal phone. The team device still shows
        // the countdown even when its captain has no action on the card.
        var oralTimer = v.Phase=="playing" && v.CurrentTeamId==team.Id && v.Game is "draw" or "mime" or "lips" or "words";
        var mode = v.Actions.Contains("buzz") ? "buzz" : v.Actions.Contains("submit") || oralTimer
            ? v.Phase=="answering" ? "response" : "timer" : "idle";
        var remaining = v.Phase=="answering" ? v.ResponseRemainingMs : v.RemainingMs;
        var window = binding == "" ? m.Window : Identity.Hash(binding + ":" + m.Window)[..32];
        return new DeviceStatus(window,mode,remaining,mode=="buzz",won);
    }

    internal async Task<DeviceStatus> Device(HttpContext ctx, Press? press)
    {
        var bearer = ctx.Request.Headers.Authorization.ToString();
        if (!bearer.StartsWith("Bearer ",StringComparison.Ordinal) || bearer.Length != 50)
            throw Fault.Unauthorized();
        var digest = Identity.Hash(bearer[7..]);
        await using var db = await pool.OpenConnectionAsync();
        // Never hold a controller row lock while waiting for the game transaction.
        var registered = await db.Scalar("SELECT id FROM controllers WHERE digest=$1",digest);
        if (registered != null && press == null)
            await db.Exec("""
                UPDATE controllers SET last_seen=now() WHERE digest=$1
                AND (last_seen IS NULL OR last_seen < now()-interval '10 seconds')
                """,digest);
        await using var tx = await db.BeginTransactionAsync();
        var room = await db.Scalar("SELECT room_id FROM devices WHERE digest=$1 AND expires>now()",digest);
        if (room == null)
        {
            if (registered == null) throw Fault.Unauthorized();
            RequestLimits.Device(ctx,digest);
            if (press != null) throw Fault.Stale();
            return new DeviceStatus("","idle",0,false,false);
        }
        RequestLimits.Device(ctx,digest);
        var m = await Load(db,room,press!=null);
        var link = (await db.Rows("""
            SELECT team_id,coalesce(binding_id,'') FROM devices
            WHERE digest=$1 AND room_id=$2 AND expires>clock_timestamp()
            """,r=>new {TeamId=r.GetString(0),Binding=r.GetString(1)},digest,room)).SingleOrDefault()
            ?? throw Fault.Unauthorized();
        var team = m.Teams.SingleOrDefault(t=>t.Id==link.TeamId) ?? throw Fault.Denied();
        // Keep the binding if the owner switches back to team phones in the lobby.
        if (m.ControlMode=="organizer")
        {
            if (press!=null) throw Fault.Stale();
            return new DeviceStatus("","idle",0,false,false);
        }
        var binding = link.Binding;
        var now = DateTimeOffset.UtcNow;
        if (press == null)
        {
            Engine.Tick(m,now);
            return Status(m,team,now,binding);
        }
        CheckId(press.RequestId);
        var actor = "device-" + (binding == "" ? digest : binding);
        var cached = await db.Scalar("""
            SELECT result::text FROM commands WHERE room_id=$1 AND actor=$2 AND request_id=$3
            """,room,actor,press.RequestId);
        if (cached != null) return JsonSerializer.Deserialize<DeviceStatus>(cached,Db.Json)!;
        if (await Advance(db,m,now))
        {
            await Commit(db,tx,m,"system","tick",Identity.Id());
            throw Fault.Stale();
        }
        var state = Status(m,team,now,binding);
        if (!state.Armed || state.Window != press.Window) throw Fault.Stale();
        // Only the official phone can submit text. Timer modes are read-only.
        var move = new Move {Type="buzz"};
        try { Engine.Apply(m,team.OfficialId,team.Name,move,now); }
        catch (InvalidOperationException) { throw Fault.Stale(); }
        var result = Status(m,team,now,binding);
        await Commit(db,tx,m,actor,move.Type,press.RequestId,result);
        return result;
    }
}
