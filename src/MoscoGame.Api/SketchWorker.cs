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
    private const int SketchLevelAttempts=5;
    private sealed record SketchTask(string Batch,Actor Owner,SketchOptions Options,int Revision,
        string Redraw,string Subject,int CardRevision,int Produced,int Attempts);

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
                    coalesce(d.id,''),coalesce(d.card->>'answer',''),coalesce(d.revision,0),b.produced,b.attempts
                FROM sketch_batches b JOIN accounts a ON a.id=b.owner_id
                LEFT JOIN sketches d ON d.batch_id=b.id AND d.state='redraw'
                WHERE (b.state='running' AND b.produced<b.target)
                    OR (d.id IS NOT NULL AND b.state IN ('complete','cancelled','partial')
                        AND NOT EXISTS(SELECT 1 FROM generation_queue q WHERE q.owner_id=b.owner_id AND q.state='running')
                        AND NOT EXISTS(SELECT 1 FROM generation_controls g WHERE g.owner_id=b.owner_id AND g.paused))
                ORDER BY b.turn_at,d.created LIMIT 1
                """,r=>new SketchTask(r.GetString(0),new Actor(r.GetString(1),r.GetString(2),"user","",
                    config.GetValue("MOSCO_INVITE_ONLY",false) && r.GetBoolean(3)),Decode<SketchOptions>(r.GetString(4)),
                    r.GetInt32(5),r.GetString(6),r.GetString(7),r.GetInt32(8),r.GetInt32(9),r.GetInt32(10)))).SingleOrDefault();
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
            var prompt=o.Instructions+"\nStile richiesto: "+o.Style+
                (o.Color?". Usa il colore per evidenziare i dettagli.":". Usa solo inchiostro 0.")+
                (job.Redraw!=""?" Ridisegna proprio questo soggetto, mantenendo identica la soluzione: "+job.Subject:"");
            var (difficulty,left)=job.Redraw==""?Segment(o.Target,job.Produced,o.Difficulty,o.Mix):(o.Difficulty,1);
            bool direct=job.Redraw=="" && await chat.SupportsDirect(job.Owner);
            int[]? open=direct && o.Difficulty==0 ? await OpenBands(job.Batch,o.Target,o.Mix,false) : null;
            if(open!=null) difficulty=SingleTarget(open,job.Attempts);
            Task<ReviewedDeck> Generate(EditorialRequest? step) =>
                chat.Generate(job.Owner,"sketch",new PartyProfile(o.Topic,difficulty,o.Audience),
                    prompt,[],ct,sketch:new SketchRequest(o.Model,step==null?exclude:[],o.BlindReview),
                    editorial:step,background:job.Redraw=="");
            var assignment=direct
                ? await DirectRequest(job.Owner,job.Batch,"sketch",o.Target-job.Produced,job.Attempts,open,exclude)
                : job.Redraw=="" && await chat.SupportsEditorial(job.Owner)
                ? await Reserve(job.Owner,job.Batch,job.Revision,"sketch",difficulty,left,1,job.Attempts,Generate,ct) : null;
            var result=job.Redraw=="" ? await Generate(assignment) : await ReplaceInvalid(()=>Generate(null),ct);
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
            await LockQueue(db,job.Owner.Id);
            // Generation always saves a draft. Review happens separately.
            if(await db.Scalar("""
                SELECT id FROM sketch_batches WHERE id=$1 AND revision=$2 AND owner_id=$3 AND options->>'scope'=$4
                    AND state='running' AND produced=$5 AND produced<target FOR UPDATE
                """,job.Batch,job.Revision,job.Owner.Id,o.Scope,job.Produced)==null) return;
            await CheckArchiveScope(db,job.Owner,o.Scope,false);
            var json=Encode(card);
            var key=PersonSheet.Key(card.Answer);
            difficulty=result.Ratings?[0]??difficulty;
            bool full=open!=null && open[difficulty-1]==0;
            if(full) await RememberFull(db,job.Batch,[card.Answer]);
            int n=full?0:await db.Exec("""
                INSERT INTO sketches(id,owner_id,batch_id,scope,card,answer_key,category,difficulty,audience,model)
                SELECT $1,$2,$3,$4,$5::jsonb,$6,$7,$8,$9,$10
                WHERE NOT EXISTS(SELECT 1 FROM sketches WHERE scope='global' AND state='approved' AND answer_key=$6)
                ON CONFLICT DO NOTHING
                """,card.Id,job.Owner.Id,job.Batch,o.Scope,json,key,
                o.Topic.Trim(),difficulty,o.Audience.Trim(),result.Model);
            var state=await db.Scalar("""
                UPDATE sketch_batches SET produced=produced+$2,attempts=CASE WHEN $2=1 THEN 0 ELSE attempts+1 END,
                    review_revision=review_revision+CASE WHEN produced+$2=target OR $2=0 AND attempts+1>=$4 THEN 1 ELSE 0 END,
                    state=CASE WHEN produced+$2=target THEN 'complete' WHEN $2=0 AND attempts+1>=$4 THEN 'partial' ELSE state END,
                    reason=CASE WHEN $3 THEN 'Quota di difficoltà già completa.' WHEN $2=0 THEN 'sketch:duplicate' ELSE '' END
                WHERE id=$1 RETURNING state
                """,job.Batch,n,full,full?SketchLevelAttempts:3);
            if(direct) await RecordGroup(db,job.Batch,result.Model,result.Report,1,n,full?1:0,
                n==1?"":full?"Quota di difficoltà già completa.":"Disegno già in archivio.",1);
            await QueueProgress(db,job.Owner.Id,state!="running");
            await tx.CommitAsync(ct);
        }
        catch(Exception ex) when(!ct.IsCancellationRequested)
        {
            string reason=ex is Fault f ? f.Message : "Generazione interrotta. Verifica il modello e il collegamento ChatGPT.";
            if(job.Redraw!="")
            {
                await using var db=await pool.OpenConnectionAsync(ct);
                await db.Exec("""
                    UPDATE sketches SET state='draft',revision=revision+1,note=$3
                    WHERE id=$1 AND revision=$2 AND state='redraw'
                    """,job.Redraw,job.CardRevision,reason);
            }
            else
            {
                // Persist a rule ID instead of provider text so it can also be shown with solutions hidden.
                if(ex is Fault { Report.DrawingIssue: {} issue } && issue.IsValid())
                    reason=$"sketch:{issue.Rule}:{issue.Stroke}";
                else if(ex is Fault { Report: {Stage:"validate",Reason:"json" or "format" or "rejected"} report })
                    reason="sketch:failed:"+report.Reason;
                await FailBatch(job.Owner.Id,job.Batch,"sketch",job.Revision,ex,ct,reason);
            }
        }
    }
}
