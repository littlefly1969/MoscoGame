using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    internal async Task<object> Bind(string id, Actor actor, DeviceTeam team, bool revoke)
    {
        await using var db = await pool.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        await Identity.RequireOwner(db,id,actor);
        var m = await Load(db,id,true);
        if (!m.Teams.Any(t=>t.Id==team.TeamId)) throw Fault.Invalid("Squadra sconosciuta.");
        await db.Exec("DELETE FROM devices WHERE room_id=$1 AND team_id=$2",id,team.TeamId);
        var token = "";
        if (!revoke)
        {
            token = Identity.Secret();
            await db.Exec("INSERT INTO devices(digest,room_id,team_id) VALUES($1,$2,$3)",
                Identity.Hash(token),id,team.TeamId);
        }
        await Commit(db,tx,m,actor.Id,revoke ? "device-revoked" : "device-assigned",Identity.Id());
        return new {token};
    }

    private static DeviceStatus Status(Match m, Team team, DateTimeOffset now)
    {
        var v = Engine.View(m,team.OfficialId,now);
        var won = v.AnswerTeamId == team.Id && v.Phase is "answering" or "verdict";
        var mode = v.Actions.Contains("buzz") ? "buzz" : v.Actions.Contains("submit")
            ? v.Phase=="answering" ? "response" : "timer" : "idle";
        var remaining = v.Phase=="answering" ? v.ResponseRemainingMs : v.RemainingMs;
        return new DeviceStatus(m.Window,mode,remaining,mode!="idle",won);
    }

    internal async Task<DeviceStatus> Device(HttpContext ctx, Press? press)
    {
        var bearer = ctx.Request.Headers.Authorization.ToString();
        if (!bearer.StartsWith("Bearer ",StringComparison.Ordinal) || bearer.Length != 50)
            throw Fault.Unauthorized();
        var digest = Identity.Hash(bearer[7..]);
        await using var db = await pool.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        var room = await db.Scalar("SELECT room_id FROM devices WHERE digest=$1 AND expires>now()",digest)
            ?? throw Fault.Unauthorized();
        var m = await Load(db,room,press!=null);
        var teamId = await db.Scalar("SELECT team_id FROM devices WHERE digest=$1 AND expires>now()",digest)
            ?? throw Fault.Unauthorized();
        var team = m.Teams.SingleOrDefault(t=>t.Id==teamId) ?? throw Fault.Denied();
        var now = DateTimeOffset.UtcNow;
        if (press == null)
        {
            Engine.Tick(m,now);
            return Status(m,team,now);
        }
        CheckId(press.RequestId);
        var actor = "device-" + digest;
        var cached = await db.Scalar("""
            SELECT result::text FROM commands WHERE room_id=$1 AND actor=$2 AND request_id=$3
            """,room,actor,press.RequestId);
        if (cached != null) return JsonSerializer.Deserialize<DeviceStatus>(cached,Db.Json)!;
        if (Engine.Tick(m,now))
        {
            await Commit(db,tx,m,"system","tick",Identity.Id());
            throw Fault.Stale();
        }
        var state = Status(m,team,now);
        if (!state.Armed || state.Window != press.Window) throw Fault.Stale();
        var move = new Move {Type=state.Mode=="buzz" ? "buzz" : "submit"};
        try { Engine.Apply(m,team.OfficialId,team.Name,move,now); }
        catch (InvalidOperationException) { throw Fault.Stale(); }
        var result = Status(m,team,now);
        await Commit(db,tx,m,actor,move.Type,press.RequestId,result);
        return result;
    }
}
