using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MoscoGame.Cards;
using Npgsql;

namespace MoscoGame.Api;

// MoscoGame runs one API per database. A task stays pending until its result commits.
// No SQL connection, session cookie or OpenAI credential is carried into the image process.
internal sealed class PersonWorker(Rooms rooms,ILogger<PersonWorker> log):BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken ct) =>
        Task.WhenAll(RunLane(false,ct),RunLane(true,ct));

    private async Task RunLane(bool photos,CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await rooms.PrepareNextPerson(photos,ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogError("Coda personaggi non disponibile ({Error})",ex.GetType().Name); }
            await Task.Delay(TimeSpan.FromSeconds(2),ct);
        }
    }
}

public sealed partial class Rooms
{
    private sealed record BatchTask(string Id,Actor Owner,BatchOptions Options,int Needed,int Waiting,int Generation,int Attempts);
    private sealed record ImageTask(string Id,int Revision,string Name,int Page);
    private sealed record CandidateInfo(string Source,string License,int Score,int[][] Points,string Warning,string? Wikipedia=null,int Position=0);
    private sealed record PhotoResult(CandidateInfo Info,byte[] Jpeg);

    internal async Task PrepareNextPerson(bool photos,CancellationToken ct)
    {
        BatchTask task;
        ImageTask? image=null;
        string[] exclude=[];
        await using (var db=await pool.OpenConnectionAsync(ct))
        {
            var tasks=await db.Rows("""
                SELECT b.id,a.id,a.name,a.can_invite,b.options::text,
                  b.target-counts.filled,counts.waiting,b.generation,b.attempts
                FROM person_batches b JOIN accounts a ON b.owner_id=a.id
                CROSS JOIN LATERAL (
                    SELECT count(*) FILTER(WHERE state<>'rejected')::int AS filled,
                        count(*) FILTER(WHERE state='search')::int AS waiting
                    FROM person_drafts WHERE batch_id=b.id
                ) counts
                WHERE (b.state='running' AND (($1 AND counts.waiting>0)
                    OR (NOT $1 AND counts.waiting=0 AND counts.filled<b.target)))
                    OR ($1 AND b.state IN ('complete','partial','cancelled')
                        AND b.id IN (SELECT batch_id FROM person_drafts WHERE state='search')
                        AND NOT EXISTS(SELECT 1 FROM generation_controls g WHERE g.owner_id=b.owner_id AND g.paused))
                ORDER BY b.turn_at LIMIT 1
                """,r=>new BatchTask(r.GetString(0),new Actor(r.GetString(1),r.GetString(2),"user","",
                    config.GetValue("MOSCO_INVITE_ONLY",false) && r.GetBoolean(3)),Decode<BatchOptions>(r.GetString(4)),
                    r.GetInt32(5),r.GetInt32(6),r.GetInt32(7),r.GetInt32(8)),photos);
            if (tasks.Count==0) return;
            task=tasks[0];
            await db.Exec("UPDATE person_batches SET turn_at=now() WHERE id=$1",task.Id);
            if (task.Waiting>0)
            {
                image=(await db.Rows("""
                    SELECT id,revision,sheet->>'name',page FROM person_drafts
                    WHERE batch_id=$1 AND state='search' ORDER BY page DESC,created LIMIT 1
                    """,r=>new ImageTask(r.GetString(0),r.GetInt32(1),r.GetString(2),r.GetInt32(3)),task.Id)).SingleOrDefault();
                if (image==null) return;
            }
            else
                exclude=(await db.Rows("""
                    SELECT d.sheet->>'name' FROM person_drafts d JOIN person_batches b ON d.batch_id=b.id
                    WHERE b.owner_id=$1 ORDER BY d.created DESC LIMIT 200
                    """,r=>r.GetString(0),task.Owner.Id)).ToArray();
        }
        try
        {
            var options=task.Options;
            options.Validate(task.Owner);
            if (image!=null)
            {
                await SearchPhotos(task,image,ct);
                return;
            }
            var upgraded=await chat.SupportsEditorial(task.Owner);
            var direct=upgraded && await chat.SupportsDirect(task.Owner);
            var open=direct && options.Difficulty==0 ? await OpenBands(task.Id,options.Target,options.Mix,true) : null;
            var (band,left)=Segment(options.Target,options.Target-task.Needed,0,options.Mix);
            var difficulty=options.Difficulty;
            // Older clients sent a mixed portrait group without a distribution
            // and assigned each face its own rating. Preserve those existing jobs.
            if(!direct && difficulty==0 && (upgraded || options.Mix!=null))
            {
                // Both extremes of the 1–5 portrait scale participate in mixed lots.
                var start=options.Target-task.Needed;
                while(start>0 && Segment(options.Target,start-1,0,options.Mix).Level==band) start--;
                var half=(Segment(options.Target,start,0,options.Mix).Left+1)/2;
                var first=options.Target-task.Needed-start<half;
                difficulty=band switch {1=>first?1:2,2=>3,_=>first?4:5};
                if(first && band!=2) left=half-(options.Target-task.Needed-start);
            }
            else left=task.Needed;
            Task<ReviewedDeck> Generate(EditorialRequest? step) =>
                chat.Generate(task.Owner,"people",new PartyProfile((options with {Difficulty=difficulty}).Criteria,
                    difficulty switch {1 or 2=>1,4 or 5=>3,_=>2},options.Audience),
                    options.Instructions+"\n"+options.Topic,[],ct,
                    new PeopleRequest(step?.Count??Math.Min(left,4),step==null?exclude:[],options.Model),
                    editorial:step,background:true);
            ReviewedDeck? result=null;
            PlanReport? failure=null;
            string detail="";
            try
            {
                var assignment=direct
                    ? await DirectRequest(task.Owner,task.Id,"people",left,task.Attempts,open,exclude,difficulty)
                    : upgraded ? await Reserve(task.Owner,task.Id,task.Generation,"people",difficulty,left,4,
                    task.Attempts,Generate,ct,difficulty) : null;
                result=await Generate(assignment);
                if(direct && result.Report?.Counts is {} counts && counts.Valid(4,result.People?.Length))
                    detail=counts.Describe();
                else if(result.Skipped is {Length:>0} rejected)
                    detail=string.Join(". ",rejected.Select(s=>s.Describe()))+".";
            }
            catch(Fault f) when(f.Report?.CanReplace()==true) { failure=f.Report; detail=f.Report.Describe(); }
            await using var db=await pool.OpenConnectionAsync(ct);
            await using var tx=await db.BeginTransactionAsync(ct);
            await LockQueue(db,task.Owner.Id);
            if (await db.Scalar("""
                SELECT id FROM person_batches WHERE state='running' AND id=$1 AND generation=$2 AND attempts=$3 FOR UPDATE
                """,task.Id,task.Generation,task.Attempts)==null) return;
            var known=await Known(db,task.Owner.Id);
            foreach (var name in await db.Rows("""
                SELECT d.sheet->>'name' FROM person_drafts d JOIN person_batches b ON b.id=d.batch_id
                WHERE b.owner_id=$1 AND (d.batch_id=$2 OR d.state NOT IN ('approved','rejected'))
                """,r=>r.GetString(0),task.Owner.Id,task.Id)) known.Add(PersonSheet.Key(name));
            int added=0,full=0;
            var closed=new List<string>();
            foreach (var person in result?.People ?? [])
            {
                if(added>=left) { full++; continue; }
                int index=FaceBand(person.Difficulty);
                if(open!=null && open[index]==0) { full++; closed.Add(person.Name); continue; }
                if (!known.Add(PersonSheet.Key(person.Name))) continue;
                if(open!=null) open[index]--;
                await db.Exec("""
                    INSERT INTO person_drafts(id,batch_id,sheet,model) VALUES($1,$2,$3::jsonb,$4)
                    """,Identity.Id(),task.Id,Encode(difficulty==0 ? person : person with {Difficulty=difficulty}),result!.Model);
                added++;
            }
            if(direct)
            {
                if(added<left) await RememberFull(db,task.Id,closed);
                var delivered=result?.People?.Length??0;
                if(full>0) detail+=$" Quota già completa · {full}.";
                if(delivered-added-full>0) detail+=$" Personaggi già presenti · {delivered-added-full}.";
                await RecordGroup(db,task.Id,result?.Model??failure?.Model??options.Model,result?.Report??failure,
                    delivered,added,full,detail.Trim(),4);
            }
            int attempts=added>0 ? 0 : task.Attempts+1;
            if(added==0 && detail=="") detail="Personaggi già presenti in archivio.";
            var reason=added>0
                ? (detail=="" ? "" : $"{detail} Nuove bozze salvate · {added}. Il lotto continua.")
                : attempts>=3 ? $"Tre tentativi consecutivi senza nuovi personaggi. {detail}"
                : $"{detail} Tentativi senza nuove schede · {attempts} su 3. Il server riprova.";
            await db.Exec("""
                UPDATE person_batches SET attempts=$2,state=CASE WHEN $2>=3 THEN 'partial' ELSE state END,
                    reason=$3 WHERE id=$1
                """,task.Id,attempts,reason);
            await QueueProgress(db,task.Owner.Id,attempts>=3);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            await FailBatch(task.Owner.Id,task.Id,"people",task.Generation,ex,ct);
        }
    }

    private sealed record SearchReply(PhotoResult[] Photos,string? Commons=null,string? Error=null,string? Wikipedia=null);

    private static string SourceStatus(string source,string? code) => code switch
    {
        null => "",
        "busy" => $"La ricerca su {source} è sovraccarica.",
        "lag" => $"{source} è temporaneamente in ritardo.",
        "limit" => $"{source} ha raggiunto il limite di richieste. Attendi prima di riprovare.",
        "denied" => $"{source} ha negato l’accesso.",
        "timeout" => $"Tempo di ricerca scaduto su {source}.",
        "network" => $"Connessione a {source} non riuscita.",
        "format" => $"Risposta di {source} illeggibile.",
        "download" => $"Download delle immagini da {source} non riuscito.",
        "empty" => $"Nessuna foto idonea da {source}.",
        _ => $"{source} non disponibile."
    };

    private async Task<SearchReply> Acquire(ImageTask image,CancellationToken ct)
    {
        if (config["MOSCO_FACES_SOCKET"] is not {Length:>0} path)
            throw new InvalidOperationException("Servizio foto non configurato.");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(75));
        using var socket=new Socket(AddressFamily.Unix,SocketType.Stream,ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(path),timeout.Token);
        using var stream=new NetworkStream(socket,false);
        var request=Encoding.UTF8.GetBytes(Encode(new {subject=image.Name,image.Page})+"\n");
        await stream.WriteAsync(request,timeout.Token);
        using var output=new MemoryStream();
        var buffer=new byte[16384];
        while (true)
        {
            var n=await stream.ReadAsync(buffer,timeout.Token);
            if (n==0) break;
            if (output.Length+n>4*1024*1024) throw new InvalidDataException("Risposta foto troppo grande.");
            output.Write(buffer,0,n);
        }
        using var body = JsonDocument.Parse(output.ToArray());
        var root = body.RootElement;
        // A previous worker may still be serving during a rolling update.
        if (root.ValueKind == JsonValueKind.Array)
            return new SearchReply(root.Deserialize<PhotoResult[]>(Db.Json) ?? []);
        var reply = root.Deserialize<SearchReply>(Db.Json);
        return reply?.Photos != null ? reply : throw new JsonException();
    }

    private async Task SearchPhotos(BatchTask task,ImageTask image,CancellationToken ct)
    {
        var batch=task.Id;
        PhotoResult[] results=[];
        var message="Nessuna nuova foto idonea. Riprova o carica un ritratto.";

        try
        {
            var reply=await Acquire(image,ct);
            results=reply.Photos;

            if (reply.Error!=null)
                message=reply.Error=="timeout" ? "Tempo scaduto nel servizio foto. Riprova." :
                    "Il servizio foto non ha completato la ricerca. Riprova o carica una foto.";
            else if (results.Length==0 && (reply.Commons!=null || reply.Wikipedia!=null))
                message=string.Join(" ",new[] {
                    SourceStatus("Wikipedia",reply.Wikipedia),
                    SourceStatus("Wikimedia Commons",reply.Commons)
                }.Where(note=>note.Length>0));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            message=ex switch {
                OperationCanceledException => "Tempo scaduto nel servizio foto. Riprova.",
                JsonException => "Risposta del servizio foto vuota o non leggibile. Riprova.",
                _ => "Servizio foto non raggiungibile. Controlla il servizio faces o carica una foto."
            };
            logger.LogWarning("Ricerca immagini non disponibile ({Error})",ex.GetType().Name);
        }
        await using var db=await pool.OpenConnectionAsync(ct);
        await using var tx=await db.BeginTransactionAsync(ct);
        await LockQueue(db,task.Owner.Id);
        if (await db.Scalar("""
                SELECT id FROM person_batches WHERE id=$1 AND generation=$2
                  AND state IN ('running','complete','partial','cancelled') FOR UPDATE
                """,batch,task.Generation)==null ||
            await db.Scalar("SELECT id FROM person_drafts WHERE id=$1 AND state='search' AND revision=$2",
                image.Id,image.Revision)==null) return;
        var valid=results.Where(p=>p.Jpeg.Length is >0 and <=500000 && ValidPoints(p.Info.Points) &&
            p.Info.Source.Length<=300 && p.Info.License.Length<=300).Take(5).ToList();
        if (valid.Count>0)
        {
            await db.Exec("SELECT pg_advisory_xact_lock(46732493)");
            var usage=(await db.Rows("""
                SELECT coalesce(sum(octet_length(p.jpeg)),0),
                    coalesce(sum(octet_length(p.jpeg)) FILTER(WHERE b.owner_id=(SELECT owner_id FROM person_batches WHERE id=$1)),0)
                FROM person_photos p JOIN person_drafts d ON d.id=p.draft_id JOIN person_batches b ON b.id=d.batch_id
                WHERE p.draft_id<>$2
                """,r=>(Total:r.GetInt64(0),Own:r.GetInt64(1)),batch,image.Id)).Single();
            var size=valid.Sum(p=>(long)p.Jpeg.Length);
            if (usage.Total+size>512L*1024*1024 || usage.Own+size>128L*1024*1024)
            {
                valid.Clear();
                message="Quota foto temporanee raggiunta. Approva o scarta le foto già in attesa, poi riprova.";
            }
            else await db.Exec("DELETE FROM person_photos WHERE draft_id=$1",image.Id);
            for (var i=0;i<valid.Count;i++)
                await db.Exec("INSERT INTO person_photos VALUES($1,$2,$3::jsonb,$4)",
                    Identity.Id(),image.Id,Encode(valid[i].Info with {Position=i+1}),valid[i].Jpeg);
            if (valid.Count>0) message=valid[0].Info.Warning;
        }
        var state=valid.Count==0?"missing":message==""?"ready":"manual";
        if (valid.Count==0 && await db.Scalar("SELECT id FROM person_photos WHERE draft_id=$1 LIMIT 1",image.Id)!=null)
            message+=" Restano disponibili le foto della ricerca precedente.";
        await db.Exec("UPDATE person_drafts SET state=$2,note=$3,revision=revision+1 WHERE id=$1",image.Id,state,message);
        await FinishPeople(db,task.Owner.Id,batch);
        await tx.CommitAsync(ct);
    }

    // Finishing the photo pass releases the next batch without waiting for
    // human review. Missing photos remain recoverable in the archive.
    private static async Task FinishPeople(NpgsqlConnection db,string owner,string batch)
    {
        if(await db.Exec("""
            UPDATE person_batches b SET state='complete',generation=generation+1,reason=''
            WHERE id=$1 AND owner_id=$2 AND state IN ('running','queued','paused')
              AND target<=(SELECT count(*) FROM person_drafts d WHERE d.batch_id=b.id AND d.state<>'rejected')
              AND NOT EXISTS(SELECT 1 FROM person_drafts d WHERE d.batch_id=b.id AND d.state='search')
            """,batch,owner)==1) await QueueProgress(db,owner,true);
    }
}
