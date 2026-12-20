using MoscoGame.Core;

namespace MoscoGame.Api;

public record PerformerRequest(Guid Key, string Window, bool Hide=false);

public sealed partial class Rooms
{
    internal async Task<object> Performer(string id, Actor actor, PerformerRequest request)
    {
        await using var db = await pool.OpenConnectionAsync();
        await Identity.RequireOwner(db,id,actor);
        await using var tx = await db.BeginTransactionAsync();
        var match = await Load(db,id,true);
        if (request.Hide)
        {
            if (request.Key != match.PerformerKey) throw Fault.Denied();
            // The public view has not changed. Invalidate the capability without
            // rotating the window or racing a score, stroke or clock update.
            await db.Exec("UPDATE rooms SET state=state-'performerKey' WHERE id=$1",id);
            await tx.CommitAsync();
            return new { hidden = true };
        }
        return Engine.PerformerCard(match,actor.Id,request.Key,request.Window,DateTimeOffset.UtcNow)
            ?? throw Fault.Denied();
    }
}
