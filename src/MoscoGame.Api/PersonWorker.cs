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
    private sealed record BatchTask(string Id,Actor Owner,BatchOptions Options,int Needed,int Waiting);
    private bool GoogleImagesEnabled=>config.GetValue("MOSCO_GOOGLE_IMAGES_AUTHORIZED",false);
    private sealed record ImageTask(string Id,int Revision,string Name,int Page,bool AlternativeSources);
    private sealed record CandidateInfo(string Source,string License,int Score,int[][] Points,string Warning,string? Wikipedia=null,bool Google=false,int Position=0);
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
                  b.target-counts.filled,counts.waiting
                FROM person_batches b JOIN accounts a ON b.owner_id=a.id
                CROSS JOIN LATERAL (
                    SELECT count(*) FILTER(WHERE state<>'rejected')::int AS filled,
                        count(*) FILTER(WHERE state='search')::int AS waiting
                    FROM person_drafts WHERE batch_id=b.id
                ) counts
                WHERE b.state='running' AND (($1 AND counts.waiting>0) OR (NOT $1 AND counts.waiting=0 AND counts.filled<b.target))
                ORDER BY b.turn_at LIMIT 1
                """,r=>new BatchTask(r.GetString(0),new Actor(r.GetString(1),r.GetString(2),"user","",
                    config.GetValue("MOSCO_INVITE_ONLY",false) && r.GetBoolean(3)),Decode<BatchOptions>(r.GetString(4)),
                    r.GetInt32(5),r.GetInt32(6)),photos);
            if (tasks.Count==0) return;
            task=tasks[0];
            await db.Exec("UPDATE person_batches SET turn_at=now() WHERE id=$1",task.Id);
            if (task.Waiting>0)
            {
                image=(await db.Rows("""
                    SELECT id,revision,sheet->>'name',page FROM person_drafts
                    WHERE batch_id=$1 AND state='search' ORDER BY page DESC,created LIMIT 1
                    """,r=>new ImageTask(r.GetString(0),r.GetInt32(1),r.GetString(2),r.GetInt32(3),task.Options.AlternativeSources),task.Id)).SingleOrDefault();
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
                await SearchPhotos(task.Id,image,ct);
                return;
            }
            var request=new PeopleRequest(Math.Min(task.Needed,4),exclude,options.Model);
            var result=await chat.Generate(task.Owner,"people",new PartyProfile(options.Criteria,2,options.Audience,Fallback:false),
                options.Instructions+"\n"+options.Topic,[],ct,request);
            await using var db=await pool.OpenConnectionAsync(ct);
            await using var tx=await db.BeginTransactionAsync(ct);
            if (await db.Scalar("SELECT id FROM person_batches WHERE state='running' AND id=$1 FOR UPDATE",task.Id)==null) return;
            var known=await Known(db,task.Owner.Id);
            foreach (var name in await db.Rows("SELECT sheet->>'name' FROM person_drafts WHERE batch_id=$1",
                r=>r.GetString(0),task.Id)) known.Add(PersonSheet.Key(name));
            int added=0;
            foreach (var person in result.People!)
            {
                if (!known.Add(PersonSheet.Key(person.Name))) continue;
                await db.Exec("""
                    INSERT INTO person_drafts(id,batch_id,sheet,model) VALUES($1,$2,$3::jsonb,$4)
                    """,Identity.Id(),task.Id,Encode(options.Difficulty==0?person:person with {Difficulty=options.Difficulty}),result.Model);
                added++;
            }
            if (result.Skipped is {Length:>0} rejected)
            {
                var details=string.Join(". ",rejected.Select(s=>s.Describe()));
                var reason=$"Ho salvato {added} nuove bozze del gruppo. {details}. " +
                    "Premi Riprendi per preparare solo le schede mancanti (CHAT_VALIDATE_INVALID).";
                await db.Exec("UPDATE person_batches SET state='paused',reason=$2 WHERE id=$1",task.Id,reason);
            }
            else await db.Exec("""
                UPDATE person_batches SET attempts=CASE WHEN $2 THEN 0 ELSE attempts+1 END,
                state=CASE WHEN NOT $2 AND attempts>=2 THEN 'paused' ELSE state END,
                reason=CASE WHEN NOT $2 AND attempts>=2 THEN 'Tre risposte con soli duplicati. Controlla i criteri prima di riprendere.' ELSE '' END
                WHERE id=$1
                """,task.Id,added>0);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            await using var db=await pool.OpenConnectionAsync(ct);
            await db.Exec("UPDATE person_batches SET state='paused',reason=$2 WHERE id=$1 AND state='running'",
                task.Id,ex is Fault f?f.Message:"Preparazione interrotta. Verifica il connettore e riprendi il lotto.");
        }
    }

    private sealed record SearchReply(PhotoResult[] Photos,string? Commons=null,string? Error=null,
        string? Wikipedia=null,string? Google=null,int GoogleChecked=0,int GoogleFaces=0);

    private static string GoogleStatus(SearchReply reply) => reply.Google switch
    {
        "noImages" => "La pagina di Google Immagini non ha mostrato immagini visibili.",
        "small" => "Le anteprime disponibili su Google Immagini sono troppo piccole.",
        "unsupported" => "Non è stato possibile leggere il formato o l’origine delle anteprime di Google.",
        "noSource" => "Anteprime trovate su Google, ma senza un collegamento valido alla pagina originale.",
        "filtered" => $"Google Immagini · Anteprime analizzate: {reply.GoogleChecked}. " +
            $"Volti singoli con posa e dimensioni idonee: {reply.GoogleFaces}. Nessuno ha superato tutti i controlli.",
        _ => SourceStatus("Google Immagini",reply.Google)
    };

    private static string SourceStatus(string source,string? code) => code switch
    {
        null => "",
        "disabled" => "La ricerca automatica su Google Immagini non è abilitata sul server.",
        "browser" => "Browser della ricerca foto non disponibile. Controlla il servizio faces.",
        "challenge" => "Google Immagini richiede una verifica. Ricerca interrotta.",
        "hold" => "Le ricerche Google sul server sono temporaneamente sospese.",
        "consent" => "Google Immagini richiede una scelta sulla privacy. Ricerca interrotta.",
        "redirect" => "Il browser ha interrotto un reindirizzamento di Google Immagini verso una pagina non consentita.",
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

    private async Task<T> FaceRequest<T>(object command,int seconds,CancellationToken ct) where T:class
    {
        if (config["MOSCO_FACES_SOCKET"] is not {Length:>0} path)
            throw new InvalidOperationException("Servizio foto non configurato.");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        using var socket=new Socket(AddressFamily.Unix,SocketType.Stream,ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(path),timeout.Token);
        using var stream=new NetworkStream(socket,false);
        var request=Encoding.UTF8.GetBytes(Encode(command)+"\n");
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
        return JsonSerializer.Deserialize<T>(output.ToArray(),Db.Json) ?? throw new JsonException();
    }

    private async Task SearchPhotos(string batch,ImageTask image,CancellationToken ct)
    {
        PhotoResult[] results=[];
        var message="Nessuna nuova foto idonea. Riprova o carica un ritratto.";
        var googleNotice="";
        var blocked=false;
        var challenge=false;

        try
        {
            var reply=!GoogleImagesEnabled && !image.AlternativeSources ? new SearchReply([],Google:"disabled") :
                await FaceRequest<SearchReply>(new {batch,subject=image.Name,image.Page,
                    image.AlternativeSources,google=GoogleImagesEnabled},75,ct);
            if(reply.Photos==null) throw new JsonException();
            challenge=reply.Google=="challenge";
            var googleStopped=reply.Google is "challenge" or "hold" or "limit" or "denied" or "consent" or "redirect";
            blocked=!image.AlternativeSources && googleStopped;
            if (googleStopped || reply.Google=="browser")
                googleNotice=SourceStatus("Google Immagini",reply.Google);
            results=reply.Photos.Where(p=>p.Info.Google ? GoogleImagesEnabled : image.AlternativeSources).ToArray();

            if (reply.Error!=null)
                message=reply.Error=="timeout" ? "Tempo scaduto nel servizio foto. Riprova." :
                    "Il servizio foto non ha completato la ricerca. Riprova o carica una foto.";
            else if (results.Length==0 && (reply.Google!=null || reply.Commons!=null || reply.Wikipedia!=null))
                message=string.Join(" ",new[] {
                    GoogleStatus(reply),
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
        if (await db.Scalar("SELECT id FROM person_batches WHERE id=$1 AND state='running' FOR UPDATE",batch)==null ||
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
            for(int i=0;i<valid.Count;i++)
                await db.Exec("INSERT INTO person_photos VALUES($1,$2,$3::jsonb,$4)",
                    Identity.Id(),image.Id,Encode(valid[i].Info with {Position=i+1}),valid[i].Jpeg);
            if (valid.Count>0) message=(googleNotice+" "+valid[0].Info.Warning).Trim();
        }
        var state=valid.Count==0?"missing":message==""?"ready":"manual";
        var missing=valid.Count==0 && await db.Scalar("SELECT id FROM person_photos WHERE draft_id=$1 LIMIT 1",image.Id)==null;
        if (valid.Count==0 && !missing)
            message+=" Restano disponibili le foto della ricerca precedente.";
        await db.Exec("UPDATE person_drafts SET state=$2,note=$3,revision=revision+1 WHERE id=$1",image.Id,state,message);
        if (GoogleImagesEnabled || image.AlternativeSources)
        {
            var reason=blocked
                ? message+(challenge ? " Apri la verifica qui in regia entro 5 minuti, oppure usa Wikipedia e Commons."
                    : " Puoi attivare Wikipedia e Commons per recuperare le foto mancanti.")
                : "Tre ricerche consecutive senza foto. "+message;
            await db.Exec("""
                UPDATE person_batches SET google_check=$5,photo_misses=CASE WHEN $2 THEN photo_misses+1 ELSE 0 END,
                  state=CASE WHEN $3 OR ($2 AND photo_misses>=2) THEN 'paused' ELSE state END,
                  reason=CASE WHEN $3 OR ($2 AND photo_misses>=2) THEN $4 ELSE reason END
                WHERE id=$1
                """,batch,missing,blocked,reason,challenge);
        }
        await tx.CommitAsync(ct);
    }
}
