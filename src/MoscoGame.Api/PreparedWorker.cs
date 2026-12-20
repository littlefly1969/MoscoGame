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
        internal (int Level,int Left) Current => Segment(Options.Target,Produced,Options.Difficulty,Options.Mix);
        internal int WordCount => Math.Min(Current.Left,WordRequest.GroupSize);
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
            await RetryQueues(db,ct);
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
            catch(Fault f) when(f.Report?.CanReplace()==true)
            {
                rejection=f.Report.Describe();
                items=[];
                amazon="{}";
            }

            await using var db=await pool.OpenConnectionAsync(ct);
            await using var tx=await db.BeginTransactionAsync(ct);
            await LockQueue(db,job.Owner.Id);
            // Review can proceed independently. Only a pause, cancellation or
            // resume invalidates outstanding work, even if a late reply arrives.
            if(await db.Scalar("""
                SELECT id FROM prepared_batches WHERE id=$1 AND generation=$2 AND state='running'
                    AND produced=$3 AND attempts=$4 FOR UPDATE
                """,job.Batch,job.Generation,job.Produced,job.Attempts)==null) return;
            await CheckArchiveScope(db,job.Owner,o.Scope,false);
            int produced=job.Produced;
            var (level,left)=job.Current;
            var limit=produced+left;
            // Spend at most two extra attempts on a nearly complete quiz.
            // Provider failures still go through the separate queue controls.
            var retryLimit=job.Kind=="quiz" && produced>0 && o.Target-produced<=EditorialRequest.MaxCount ? 5 : 3;
            // Imported cards do not share the prepared_cards unique index.
            // Recheck them at write time even with an older PC connector.
            var imported=items.Count==0 || job.Kind=="song" ? new HashSet<string>() :
                (await db.Rows("""
                    SELECT data::text FROM cards WHERE owner_id=$1 AND data->>'game'=$2
                    """,r=>
                    {
                        var card=Decode<MoscoGame.Core.Card>(r.GetString(0));
                        return job.Kind=="words"?PersonSheet.Key(card.Answer):CardService.Fingerprint(card);
                    },job.Owner.Id,job.Kind)).ToHashSet();
            foreach(var item in items)
            {
                if(produced>=limit) break;
                if(imported.Contains(item.Key)) continue;
                produced+=await db.Exec("""
                    INSERT INTO prepared_cards(id,owner_id,kind,batch_id,scope,card,answer_key,difficulty,genre,decade,amazon,ordinal,deck,editorial_summary)
                    SELECT $1,$2,$3,$4,$5,$6::jsonb,$7,$8,$9,$10,$11::jsonb,$12,$13,$14
                    WHERE NOT EXISTS(SELECT 1 FROM prepared_cards WHERE scope='global' AND state='approved'
                        AND kind=$3 AND answer_key=$7) ON CONFLICT DO NOTHING
                    """,Identity.Id(),job.Owner.Id,job.Kind,job.Batch,o.Scope,item.Json,item.Key,item.Difficulty,
                    item.Genre,item.Decade,amazon,produced+1,o.Deck,item.Summary);
            }
            int added=produced-job.Produced;
            var attempts=added==0?job.Attempts+1:0;
            string reason="";
            if(added==0)
            {
                var detail=rejection ?? (job.Kind=="quiz" && items.Count>0
                    ? $"Proposte già presenti in archivio · {items.Count}." : "Proposta già presente in archivio.");
                var missing=job.Kind=="quiz"
                    ? $" Posti da completare nella fascia {(level==1?"facile":level==2?"media":"difficile")} · {left}." : "";
                reason=attempts>=retryLimit
                    ? $"{attempts} tentativi consecutivi senza nuove carte. {detail}{missing} Le carte già salvate restano disponibili."
                    : $"{detail}{missing} Tentativi senza nuove carte · {attempts} su {retryLimit}. Il server riprova.";
            }
            else if(job.Kind=="words" && added<job.WordCount)
                reason=$"Nuove carte salvate nel gruppo · {added} su {job.WordCount}. La generazione continua per quelle mancanti.";
            await db.Exec("""
                UPDATE prepared_batches SET produced=$2,attempts=$3,turn_at=now(),
                    revision=revision+CASE WHEN kind='song' AND $2<target AND $3<$5 THEN 0 ELSE 1 END,
                    state=CASE WHEN $2=target THEN 'complete' WHEN $3>=$5 THEN 'partial' ELSE 'running' END,
                    reason=$4 WHERE id=$1
                """,job.Batch,produced,attempts,reason,retryLimit);
            await QueueProgress(db,job.Owner.Id,produced==o.Target || attempts>=retryLimit);
            await tx.CommitAsync(ct);
        }
        catch(Exception e) when(!ct.IsCancellationRequested)
        {
            logger.LogWarning("Errore nella preparazione {Kind} ({Error})",job.Kind,e.GetType().Name);
            await FailBatch(job.Owner.Id,job.Batch,job.Kind,job.Generation,e,ct);
        }
    }
}
