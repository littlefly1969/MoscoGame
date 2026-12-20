using MoscoGame.Cards;
using MoscoGame.Core;

namespace MoscoGame.Api;

// Like PersonWorker, runs under the API's exclusive database lease. The network
// call never holds an archive lock. Restart resumes from the committed count.
internal sealed class SketchWorker(Rooms rooms,ILogger<SketchWorker> log):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(2));
        while(await timer.WaitForNextTickAsync(ct))
        {
            try { await rooms.PrepareSketch(ct); }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) { break; }
            catch(Exception e) { log.LogError("Coda disegni non disponibile ({Error})",e.GetType().Name); }
        }
    }
}

public sealed partial class Rooms
{
    private sealed record SketchTask(string Batch,Actor Owner,SketchOptions Options,int Revision,
        string Redraw,string Subject,int CardRevision,int Produced);

    internal async Task PrepareSketch(CancellationToken ct)
    {
        SketchTask? job;
        string[] exclude=[];
        await using(var db=await pool.OpenConnectionAsync(ct))
        {
            job=(await db.Rows("""
                SELECT b.id,a.id,a.name,a.can_invite,
                    (CASE WHEN d.id IS NULL THEN b.options ELSE b.options || jsonb_build_object(
                        'topic',d.category,'difficulty',d.difficulty,'audience',d.audience) END)::text,b.revision,
                    coalesce(d.id,''),coalesce(d.card->>'answer',''),coalesce(d.revision,0),b.produced
                FROM sketch_batches b JOIN accounts a ON a.id=b.owner_id
                LEFT JOIN sketches d ON d.batch_id=b.id AND d.state='redraw'
                WHERE (b.state='running' AND b.produced<b.target) OR (d.id IS NOT NULL AND b.state<>'paused')
                ORDER BY b.turn_at,d.created LIMIT 1
                """,r=>new SketchTask(r.GetString(0),new Actor(r.GetString(1),r.GetString(2),"user","",
                    config.GetValue("MOSCO_INVITE_ONLY",false) && r.GetBoolean(3)),Decode<SketchOptions>(r.GetString(4)),
                    r.GetInt32(5),r.GetString(6),r.GetString(7),r.GetInt32(8),r.GetInt32(9)))).SingleOrDefault();
            if(job==null) return;
            await db.Exec("UPDATE sketch_batches SET turn_at=now() WHERE id=$1",job.Batch);
            if(job.Redraw=="")
                exclude=(await db.Rows("""
                    SELECT card->>'answer' FROM sketches WHERE owner_id=$1 ORDER BY created DESC LIMIT 100
                    """,r=>r.GetString(0),job.Owner.Id)).ToArray();
        }
        try
        {
            var o=job.Options;
            o.Validate(job.Owner);
            // Advance only after a saved sketch. A redraw already carries its own level.
            if(o.Difficulty==0) o=o with { Difficulty=1+job.Produced%3 };
            var prompt=o.Instructions+"\nStile richiesto: "+o.Style+
                (o.Color?". Usa il colore per evidenziare i dettagli.":". Usa solo inchiostro 0.")+
                (job.Redraw!=""?" Ridisegna proprio questo soggetto, mantenendo identica la soluzione: "+job.Subject:"");
            Task<ReviewedDeck> Generate() => chat.Generate(job.Owner,"sketch",new PartyProfile(o.Topic,o.Difficulty,o.Audience),
                prompt,[],ct,sketch:new SketchRequest(o.Model,exclude,o.BlindReview));
            var result=job.Redraw=="" ? await Generate() : await ReplaceInvalid(Generate,ct);
            if(o.Model!="" && o.Model!=result.Model) throw Fault.Invalid("Il modello ricevuto è diverso da quello scelto.");
            var card=result.Cards.Single();
            if(!o.Color) foreach(var line in card.Ink!) line[0]=0;
            await using var db=await pool.OpenConnectionAsync(ct);
            if(job.Redraw!="")
            {
                if(PersonSheet.Key(card.Answer)!=PersonSheet.Key(job.Subject))
                    throw Fault.Invalid("Soggetto diverso. Ho conservato il disegno precedente.");
                card.Id=job.Redraw;
                await db.Exec("""
                    UPDATE sketches SET state='draft',card=$3::jsonb,model=$4,revision=revision+1,note=''
                    WHERE id=$1 AND revision=$2 AND state='redraw'
                    """,job.Redraw,job.CardRevision,Encode(card),result.Model);
                return;
            }
            await using var tx=await db.BeginTransactionAsync(ct);
            // Read consent at commit time, never from the job queued before the
            // remote call. Manual edits, cancellation and bulk review share this lock.
            if(await db.Scalar("""
                SELECT id FROM sketch_batches WHERE id=$1 AND revision=$2 AND owner_id=$3 AND options->>'scope'=$4
                    AND state='running' AND produced=$5 AND produced<target FOR UPDATE
                """,job.Batch,job.Revision,job.Owner.Id,o.Scope,job.Produced)==null) return;
            var approve=await ApprovingBatch(job.Owner.Id,job.Batch);
            await CheckArchiveScope(db,job.Owner,o.Scope,approve);
            var json=Encode(card);
            var key=PersonSheet.Key(card.Answer);
            if(approve && !ValidSketch(json,key))
                throw Fault.Invalid("Il nuovo disegno non supera i controlli di validità.");
            int n=await db.Exec("""
                INSERT INTO sketches(id,owner_id,batch_id,scope,card,answer_key,category,difficulty,audience,model,
                                     state,revision)
                SELECT $1,$2,$3,$4,$5::jsonb,$6,$7,$8,$9,$10,$11,$12
                WHERE NOT EXISTS(SELECT 1 FROM sketches WHERE scope='global' AND state='approved' AND answer_key=$6)
                ON CONFLICT DO NOTHING
                """,card.Id,job.Owner.Id,job.Batch,o.Scope,json,key,
                o.Topic.Trim(),o.Difficulty,o.Audience.Trim(),result.Model,approve?"approved":"draft",approve?2:1);
            var state=await db.Scalar("""
                UPDATE sketch_batches SET produced=produced+$2,attempts=CASE WHEN $2=1 THEN 0 ELSE attempts+1 END,
                    review_revision=review_revision+CASE WHEN $2=0 AND attempts>=2 THEN 1 ELSE 0 END,
                    state=CASE WHEN produced+$2=target THEN 'complete' WHEN $2=0 AND attempts>=2 THEN 'paused' ELSE state END,
                    reason=CASE WHEN $2=0 THEN 'sketch:duplicate' ELSE '' END
                WHERE id=$1 RETURNING state
                """,job.Batch,n);
            if(state=="complete") await CommitBatchDecision(tx,job.Owner.Id,job.Batch,false);
            else await tx.CommitAsync(ct);
        }
        catch(Exception ex) when(!ct.IsCancellationRequested)
        {
            string reason=ex is Fault f ? f.Message : "Generazione interrotta. Verifica il modello e il collegamento ChatGPT.";
            await using var db=await pool.OpenConnectionAsync(ct);
            if(job.Redraw!="")
                await db.Exec("""
                    UPDATE sketches SET state='draft',revision=revision+1,note=$3
                    WHERE id=$1 AND revision=$2 AND state='redraw'
                    """,job.Redraw,job.CardRevision,reason);
            else
            {
                // Persist a rule ID instead of provider text so it can also be shown with solutions hidden.
                if(ex is Fault { Report.DrawingIssue: {} issue } && issue.IsValid())
                    reason=$"sketch:{issue.Rule}:{issue.Stroke}";
                else if(ex is Fault { Report: {Stage:"validate",Reason:"json" or "format" or "rejected"} report })
                    reason="sketch:failed:"+report.Reason;
                bool retry=ex is Fault failure && failure.Report?.CanReplace()==true;
                await db.Exec("""
                    UPDATE sketch_batches SET reason=$3,revision=revision+1,
                        attempts=CASE WHEN $4 THEN attempts+1 ELSE attempts END,
                        state=CASE WHEN $4 AND attempts<2 THEN 'running' ELSE 'paused' END,
                        review_revision=review_revision+CASE WHEN $4 AND attempts<2 THEN 0 ELSE 1 END
                    WHERE id=$1 AND revision=$2 AND state='running'
                    """,job.Batch,job.Revision,reason,retry);
            }
        }
    }
}
