using MoscoGame.Cards;
using MoscoGame.Core;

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
    private record PrepJob(string Batch,Actor Owner,string Kind,PrepOptions Options,int Generation,int Produced,int Attempts);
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
            exclude=(await db.Rows("""
                SELECT CASE WHEN kind='song' THEN (card->>'title') || ' - ' || (card->>'artist')
                    ELSE card->>'answer' END FROM prepared_cards
                WHERE kind=$1 AND (owner_id=$2 OR (scope='global' AND state='approved'))
                ORDER BY (batch_id=$3) DESC,ordinal DESC LIMIT 200
                """,r=>r.GetString(0),job.Kind,job.Owner.Id,job.Batch)).ToArray();
        }
        try
        {
            var o=job.Options;
            o.Validate(job.Owner,job.Kind);
            var position=job.Produced+job.Attempts;
            var song=job.Kind=="song";
            int index=song?position:job.Produced/6;
            int difficulty=o.Difficulty==0?1+(index+index/9)%3:o.Difficulty;
            var topic=o.Topic;
            var instructions=o.Instructions;
            var decade=o.Decade==0?Eras[position%Eras.Length]:o.Decade;
            if(song)
            {
                var genre=!string.IsNullOrWhiteSpace(o.Genre)?o.Genre:
                    decade<1980?EarlyGenres[position%EarlyGenres.Length]:Genres[position%Genres.Length];
                topic=$"{topic} · {genre} · {decade}–{Math.Min(DateTime.UtcNow.Year,decade+9)}".Trim(' ','·');
                instructions+=$"\nRispetta genere ed epoca richiesti. Preferisci un brano {(position%2==0?"italiano":"internazionale")} se compatibile.";
            }
            else if(exclude.Length>0)
            {
                var skip=string.Join(", ",exclude.Take(40));
                instructions+="\nEvita i soggetti già usati: "+(skip.Length>800?skip[..800]:skip);
            }
            var deck=await chat.Generate(job.Owner,song?"songbook":"words",
                new PartyProfile(topic,difficulty,o.Audience,Fallback:false).Checked(),instructions,[],ct,
                songbook:song?new SongRequest(o.Model,exclude):null);
            var items=new List<PreparedItem>();
            string amazon="{}";
            if(song)
            {
                var sheet=deck.Song??throw Fault.Invalid("Nessuna scheda canzone ricevuta.");
                if(sheet.Year/10*10!=decade) throw Fault.Invalid("Brano fuori dal decennio richiesto. Riprova.");
                items.Add(ParsePrepared(job.Kind,Encode(sheet),difficulty));
                amazon=Encode(await catalog.Check(sheet.Title,sheet.Artist,ct));
            }
            else foreach(var card in deck.Cards) items.Add(ParsePrepared(job.Kind,Encode(card),difficulty));

            await using var db=await pool.OpenConnectionAsync(ct);
            await using var tx=await db.BeginTransactionAsync(ct);
            // Review can proceed independently. Only a pause, cancellation or
            // resume invalidates outstanding work, even if a late reply arrives.
            if(await db.Scalar("""
                SELECT id FROM prepared_batches WHERE id=$1 AND generation=$2 AND state='running'
                    AND produced=$3 FOR UPDATE
                """,job.Batch,job.Generation,job.Produced)==null) return;
            var approve=song && await ApprovingBatch(job.Owner.Id,job.Batch,job.Kind);
            await CheckArchiveScope(db,job.Owner,o.Scope,approve);
            int produced=job.Produced;
            foreach(var item in items)
            {
                if(produced>=o.Target) break;
                produced+=await db.Exec("""
                    INSERT INTO prepared_cards(id,owner_id,kind,batch_id,scope,card,answer_key,difficulty,genre,decade,amazon,ordinal,state,revision)
                    SELECT $1,$2,$3,$4,$5,$6::jsonb,$7,$8,$9,$10,$11::jsonb,$12,$13,$14
                    WHERE NOT EXISTS(SELECT 1 FROM prepared_cards WHERE scope='global' AND state='approved'
                        AND kind=$3 AND answer_key=$7) ON CONFLICT DO NOTHING
                    """,Identity.Id(),job.Owner.Id,job.Kind,job.Batch,o.Scope,item.Json,item.Key,item.Difficulty,
                    item.Genre,item.Decade,amazon,produced+1,approve?"approved":"draft",approve?2:1);
            }
            var attempts=produced==job.Produced?job.Attempts+1:0;
            await db.Exec("""
                UPDATE prepared_batches SET produced=$2,attempts=$3,turn_at=now(),
                    revision=revision+CASE WHEN kind='song' AND $2<target AND $3<3 THEN 0 ELSE 1 END,
                    state=CASE WHEN $2=target THEN 'complete' WHEN $3>=3 THEN 'paused' ELSE 'running' END,
                    reason=CASE WHEN $3>=3 THEN 'Solo duplicati. Riprendi per riprovare.' ELSE '' END WHERE id=$1
                """,job.Batch,produced,attempts);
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
                WHERE id=$1 AND generation=$2 AND state='running'
                """,job.Batch,job.Generation,e is Fault f?f.Message:"Preparazione interrotta. Verifica il collegamento e riprova.");
            if(changed==1 && job.Kind=="song") await CommitBatchDecision(tx,job.Owner.Id,job.Batch,false,job.Kind);
            else await tx.CommitAsync(ct);
        }
    }
}
