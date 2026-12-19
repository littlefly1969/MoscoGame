using MoscoGame.Cards;

namespace MoscoGame.Api;

internal sealed class PreparedWorker(Rooms rooms,AmazonCatalog amazon,ILogger<PreparedWorker> log):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
        while(await timer.WaitForNextTickAsync(ct))
        {
            try { await rooms.PrepareNext(amazon,ct); }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) { break; }
            catch(Exception e) { log.LogError("Coda di preparazione non disponibile ({Error})",e.GetType().Name); }
        }
    }
}

public sealed partial class Rooms
{
    private record PrepJob(string Batch,Actor Owner,string Kind,PrepOptions Options,int Generation,int Produced,int Attempts)
    {
        // Keep six-card groups for large batches. Split short mixed batches
        // across the levels, including when a partial group has to be retried.
        internal int WordGroupSize => Options.Difficulty==0
            ? Math.Clamp(Options.Target/3,1,WordRequest.GroupSize) : WordRequest.GroupSize;
        internal int WordCount => Math.Min(Options.Target-Produced,WordGroupSize-Produced%WordGroupSize);
    }
    private static readonly string[] Genres=["Pop","Rock","Soul e R&B","Cantautorato","Dance","Jazz","Hip hop","Folk","Disco"];
    private static readonly string[] EarlyGenres=["Rock","Jazz","Canzone italiana","Soul","Folk"];
    private static readonly int[] Eras=[1990,1970,2010,1980,2000,1960,2020,1950];

    // The API owns the database worker lease. Never keep a connection or a
    // transaction open during generation or during the metadata query.
    internal async Task PrepareNext(AmazonCatalog catalog,CancellationToken ct)
    {
        PrepJob? job;
        string[] exclude;
        await using(var db=await pool.OpenConnectionAsync(ct))
        {
            job=(await db.Rows("""
                SELECT b.id,a.id,a.name,a.can_invite,b.kind,b.options::text,b.generation,b.produced,b.attempts
                FROM prepared_batches b JOIN accounts a ON a.id=b.owner_id
                WHERE b.state='running' AND b.produced<b.target ORDER BY b.turn_at LIMIT 1
                """,r=>new PrepJob(r.GetString(0),new Actor(r.GetString(1),r.GetString(2),"user","",
                    config.GetValue("MOSCO_INVITE_ONLY",false) && r.GetBoolean(3)),r.GetString(4),
                    Decode<PrepOptions>(r.GetString(5)),r.GetInt32(6),r.GetInt32(7),r.GetInt32(8)))).SingleOrDefault();
            if(job==null) return;
            exclude=await RecentTopics(db,job);
        }
        try
        {
            var o=job.Options;
            List<PreparedItem> items;
            string amazon;
            string? rejection=null;
            try { (items,amazon)=await GeneratePrepared(job,exclude,catalog,ct); }
            catch(Fault f) when(job.Kind=="words" && f.Report is
                {Stage:"validate",Reason:"invalid",HttpStatus:null,ProviderCode:null,Issue:null,DrawingIssue:null})
            {
                // A completed review with no usable cards counts like a duplicate-only
                // reply. Never repeat transport, login, quota or explicit review failures.
                rejection=f.Report.WordIssue is { } issue ? issue.Describe()+"." : "Nessuna carta conforme alle regole.";
                items=[];
                amazon="{}";
            }

            await using var db=await pool.OpenConnectionAsync(ct);
            await using var tx=await db.BeginTransactionAsync(ct);
            // Review can proceed independently. Only a pause, cancellation or
            // resume invalidates outstanding work, even if a late reply arrives.
            if(await db.Scalar("""
                SELECT id FROM prepared_batches WHERE id=$1 AND generation=$2 AND state='running'
                    AND produced=$3 AND attempts=$4 FOR UPDATE
                """,job.Batch,job.Generation,job.Produced,job.Attempts)==null) return;
            var approve=job.Kind=="song" && await ApprovingBatch(job.Owner.Id,job.Batch,job.Kind);
            await CheckArchiveScope(db,job.Owner,o.Scope,approve);
            int produced=job.Produced;
            foreach(var item in items)
            {
                if(produced>=o.Target) break;
                produced+=await db.Exec("""
                    INSERT INTO prepared_cards(id,owner_id,kind,batch_id,scope,card,answer_key,difficulty,genre,decade,amazon,ordinal,state,revision,deck)
                    SELECT $1,$2,$3,$4,$5,$6::jsonb,$7,$8,$9,$10,$11::jsonb,$12,$13,$14,$15
                    WHERE NOT EXISTS(SELECT 1 FROM prepared_cards WHERE scope='global' AND state='approved'
                        AND kind=$3 AND answer_key=$7) ON CONFLICT DO NOTHING
                    """,Identity.Id(),job.Owner.Id,job.Kind,job.Batch,o.Scope,item.Json,item.Key,item.Difficulty,
                    item.Genre,item.Decade,amazon,produced+1,approve?"approved":"draft",approve?2:1,o.Deck);
            }
            int added=produced-job.Produced;
            var attempts=added==0?job.Attempts+1:0;
            string reason=attempts>=3?"Solo duplicati. Riprendi per riprovare.":"";
            if(job.Kind=="words" && added<job.WordCount)
            {
                if(added>0)
                    reason=$"Nuove carte salvate nel gruppo · {added} su {job.WordCount}. La generazione continua per quelle mancanti.";
                else
                {
                    var detail=rejection ?? "Soggetti già presenti in archivio.";
                    reason=attempts>=3
                        ? $"Tre gruppi consecutivi senza nuove carte. {detail} Le carte già salvate restano disponibili."
                        : $"{detail} Gruppi senza nuove carte · {attempts} su 3. Il server cerca altri soggetti.";
                }
            }
            await db.Exec("""
                UPDATE prepared_batches SET produced=$2,attempts=$3,turn_at=now(),
                    revision=revision+CASE WHEN kind='song' AND $2<target AND $3<3 THEN 0 ELSE 1 END,
                    state=CASE WHEN $2=target THEN 'complete' WHEN $3>=3 THEN 'paused' ELSE 'running' END,
                    reason=$4 WHERE id=$1
                """,job.Batch,produced,attempts,reason);
            if(approve && (produced==o.Target || attempts>=3))
                await CommitBatchDecision(tx,job.Owner.Id,job.Batch,false,job.Kind);
            else await tx.CommitAsync(ct);
        }
        catch(Exception e) when(!ct.IsCancellationRequested)
        {
            logger.LogWarning("Preparazione {Kind} sospesa ({Error})",job.Kind,e.GetType().Name);
            await using var db=await pool.OpenConnectionAsync(ct);
            await using var tx=await db.BeginTransactionAsync(ct);
            int changed=await db.Exec("""
                UPDATE prepared_batches SET state='paused',revision=revision+1,reason=$3
                WHERE id=$1 AND generation=$2 AND state='running' AND produced=$4 AND attempts=$5
                """,job.Batch,job.Generation,e is Fault f?f.Message:"Preparazione interrotta. Verifica il collegamento e riprova.",
                job.Produced,job.Attempts);
            if(changed==1 && job.Kind=="song") await CommitBatchDecision(tx,job.Owner.Id,job.Batch,false,job.Kind);
            else await tx.CommitAsync(ct);
        }
    }
}
