using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Identity
{
    // Guest credentials grant access to one existing seat, never an account.
    private async Task<object> MakeSeatCode(HttpContext ctx)
    {
        var actor=await Authenticate(ctx,allowGuest:true);
        if(actor.Role!="guest") throw Fault.Denied();
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        var match=await Rooms.Load(db,actor.RoomId,true);
        if(match.Phase=="finished" || !match.Members.Any(p=>p.Id==actor.Id && !p.Offline)) throw Fault.Denied();
        if(await db.Scalar("SELECT guest_id FROM sessions WHERE digest=$1 AND expires>clock_timestamp()",
            actor.SessionKey)==null) throw Fault.Unauthorized();
        var code=Code()+Code();
        await db.Exec("""
            INSERT INTO seat_codes(digest,room_id,guest_id,expires) VALUES($1,$2,$3,now()+interval '48 hours')
            ON CONFLICT(guest_id) DO UPDATE SET digest=$1,expires=EXCLUDED.expires
            """,Hash(code),actor.RoomId,actor.Id);
        await tx.CommitAsync();
        return new { code };
    }

    private async Task<Actor> RecoverSeat(HttpContext ctx,PairCode input)
    {
        var digest=Hash(Clean(input.Code).Replace("-","").Replace(" ",""));
        await using var db=await pool.OpenConnectionAsync();
        if(ctx.Request.Cookies.TryGetValue(Cookie,out var raw) && await ReadSession(db,Hash(raw))!=null)
            throw new Fault(409,"Usa una finestra senza sessioni attive.");
        await using var tx=await db.BeginTransactionAsync();
        var id=await db.Scalar("SELECT room_id FROM seat_codes WHERE digest=$1",digest) ?? throw Fault.Denied();
        var m=await Rooms.Load(db,id,true);
        var guest=await db.Scalar("""
            DELETE FROM seat_codes WHERE digest=$1 AND room_id=$2 AND expires>clock_timestamp()
            RETURNING guest_id
            """,digest,id);
        var member=m.Members.Find(p=>p.Id==guest && !p.Offline);
        if(member==null || m.Phase=="finished") throw Fault.Denied();
        await db.Exec("DELETE FROM sessions WHERE guest_id=$1",member.Id);
        return await Issue(ctx,db,tx,new Actor(member.Id,member.Name,"guest",id));
    }
}
