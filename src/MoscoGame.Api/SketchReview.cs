using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    internal record SketchDecision(int Revision);

    // At most one unfinished batch per owner and archive. The API holds the exclusive
    // worker lease. Neither a restart nor an old revision can restore consent.
    // A restart notice only tells when the batch began. Never persist or infer
    // how the owner approved an individual card.
    private readonly DateTime reviewSessionStart=DateTime.UtcNow;
    private readonly Dictionary<(string Owner,string Kind),string> batchApprovals=new();
    private readonly SemaphoreSlim reviewGate=new(1,1);

    internal async Task ForgetBatchApprovals(string owner)
    {
        await reviewGate.WaitAsync();
        try { batchApprovals.Remove((owner,"sketch")); batchApprovals.Remove((owner,"song")); }
        finally { reviewGate.Release(); }
    }

    // Writers already hold the batch row lock. After the database releases
    // that lock, the next writer must observe the corresponding decision.
    private async Task<bool> ApprovingBatch(string owner,string id,string kind="sketch")
    {
        await reviewGate.WaitAsync();
        try { return batchApprovals.GetValueOrDefault((owner,kind))==id; }
        finally { reviewGate.Release(); }
    }

    private async Task CommitBatchDecision(NpgsqlTransaction tx,string owner,string id,bool enable,string kind="sketch")
    {
        await reviewGate.WaitAsync();
        try
        {
            await tx.CommitAsync();
            if(enable) batchApprovals[(owner,kind)]=id;
            else if(batchApprovals.GetValueOrDefault((owner,kind))==id) batchApprovals.Remove((owner,kind));
        }
        finally { reviewGate.Release(); }
    }

    // Every explicit card operation increments revision, including withdrawal,
    // a stopped redraw and a failed redraw. Never reverse one of those decisions.
    private const string FreshSketch="""
        (s.state='draft' AND s.revision=1 AND s.note='' AND b.state<>'cancelled'
         AND s.scope=b.options->>'scope' AND NOT EXISTS (
             SELECT 1 FROM sketches pub WHERE pub.scope='global'
             AND pub.state='approved' AND pub.answer_key=s.answer_key))
        """;

    private static async Task CheckArchiveScope(NpgsqlConnection db,Actor actor,string scope,bool publishing)
    {
        if(scope=="private") return;
        if(scope!="global" || !actor.CanInvite ||
            await db.Scalar("SELECT id FROM accounts WHERE id=$1 AND can_invite FOR SHARE",actor.Id)==null)
            throw Fault.Denied();
        // Serialize public approvals across owners so a concurrent duplicate can
        // be skipped without rolling back every other approval in a batch.
        if(publishing) await db.Exec("SELECT pg_advisory_xact_lock(46732495)");
    }

    private static bool ValidSketch(string raw,string key)
    {
        try
        {
            var card=Decode<Card>(raw);
            if(card?.Game!="sketch") return false;
            var parsed=PlanCards.Parse("sketch",Encode(new {card.Game,card.Answer,card.Variants,
                card.Ink,review=card.Explanation}));
            return PersonSheet.Key(parsed.Answer)==key;
        }
        catch(Exception ex) when(ex is InvalidOperationException or JsonException or ArgumentException)
        { return false; }
    }

    private async Task<object> ReviewBatch(Actor actor,string id,bool enable,int revision)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        var batch=(await db.Rows("""
            SELECT options->>'scope',target,produced FROM sketch_batches
            WHERE id=$1 AND owner_id=$2 AND review_revision=$3
                AND state IN ('running','paused','complete') FOR UPDATE
            """,r=>new {scope=r.GetString(0),target=r.GetInt32(1),produced=r.GetInt32(2)},
            id,actor.Id,revision)).SingleOrDefault()??throw Changed();
        if(await ApprovingBatch(actor.Id,id)==enable) throw Changed();
        var approved=0;
        if(enable)
        {
            await CheckArchiveScope(db,actor,batch.scope,true);
            if(await db.Scalar("""
                SELECT id FROM sketches WHERE batch_id=$1 AND owner_id=$2 AND scope=$3
                    AND state='approved' LIMIT 1
                """,id,actor.Id,batch.scope)==null)
                throw new Fault(409,"Approva prima almeno un disegno di questo lotto singolarmente.");

            var pending=await db.Rows($"""
                SELECT s.id,s.card::text,s.answer_key,s.category,s.audience
                FROM sketches s JOIN sketch_batches b ON b.id=s.batch_id
                WHERE s.batch_id=$1 AND s.owner_id=$2 AND {FreshSketch}
                ORDER BY s.id FOR UPDATE OF s
                """,r=>new {id=r.GetString(0),valid=SketchLabel(r.GetString(3)) && SketchLabel(r.GetString(4))
                    && ValidSketch(r.GetString(1),r.GetString(2))},id,actor.Id);
            var ids=pending.Where(p=>p.valid).Select(p=>p.id).ToArray();
            if(ids.Length>0)
                approved=await db.Exec("""
                    UPDATE sketches SET state='approved',revision=revision+1
                    WHERE id=ANY($1::text[]) AND batch_id=$2 AND owner_id=$3 AND state='draft' AND revision=1
                    """,ids,id,actor.Id);
            if(approved==0 && batch.produced>=batch.target)
                throw new Fault(409,"Non ci sono altri disegni idonei da approvare.");
        }
        // A running job reads this setting only after locking the same batch.
        // Changes to the review mode never invalidate an in-flight generation.
        await db.Exec("UPDATE sketch_batches SET review_revision=review_revision+1 WHERE id=$1",id);
        var autoApprove=enable && batch.produced<batch.target;
        await CommitBatchDecision(tx,actor.Id,id,autoApprove);
        return new {approved,autoApprove,revision=revision+1};
    }
}
