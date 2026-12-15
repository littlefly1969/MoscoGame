using System.Diagnostics;
using System.Text.Json;
using MoscoGame.Cards;
using Npgsql;

namespace MoscoGame.Api;

// MoscoGame runs one API per database. A task stays pending until its result commits.
// No SQL connection, session cookie or OpenAI credential is carried into the image process.
internal sealed class PersonWorker(Rooms rooms,ILogger<PersonWorker> log):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await rooms.PrepareNextPerson(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogError("Coda personaggi non disponibile ({Error})",ex.GetType().Name); }
            await Task.Delay(TimeSpan.FromSeconds(2),ct);
        }
    }
}

public sealed partial class Rooms
{
    private sealed record BatchTask(string Id,Actor Owner,BatchOptions Options,int Needed,int Waiting);
    private sealed record ImageTask(string Id,int Revision,string Name,int Page);
    private sealed record CandidateInfo(string Source,string License,int Score,int[][] Points,string Warning);
    private sealed record PhotoResult(CandidateInfo Info,byte[] Jpeg);

    internal async Task PrepareNextPerson(CancellationToken ct)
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
                WHERE b.state='running' AND (counts.filled<b.target OR counts.waiting>0)
                ORDER BY b.turn_at LIMIT 1
                """,r=>new BatchTask(r.GetString(0),new Actor(r.GetString(1),r.GetString(2),"user","",
                    config.GetValue("MOSCO_INVITE_ONLY",false) && r.GetBoolean(3)),Decode<BatchOptions>(r.GetString(4)),
                    r.GetInt32(5),r.GetInt32(6)));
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
            await db.Exec("""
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

    private static async Task<PhotoResult[]> Acquire(ImageTask image,CancellationToken ct)
    {
        var info=new ProcessStartInfo("/opt/faces/bin/python") {RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false};
        info.ArgumentList.Add("-I");
        info.ArgumentList.Add("/opt/faces/search.py");
        info.Environment.Clear();
        info.Environment["OPENBLAS_NUM_THREADS"]="1";
        info.Environment["OPENCV_IO_MAX_IMAGE_PIXELS"]="16000000";
        using var process=Process.Start(info)??throw new InvalidOperationException();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(70));
        using var registration=timeout.Token.Register(()=>{try{process.Kill();}catch(InvalidOperationException){}});
        await process.StandardInput.WriteLineAsync(Encode(new {image.Name,image.Page}));
        process.StandardInput.Close();
        var errors=process.StandardError.ReadToEndAsync(timeout.Token);
        var output=await process.StandardOutput.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
        await errors;
        if (process.ExitCode!=0) throw new InvalidOperationException();
        return Decode<PhotoResult[]>(output);
    }

    private async Task SearchPhotos(string batch,ImageTask image,CancellationToken ct)
    {
        PhotoResult[] results=[];
        var message="Nessuna nuova foto idonea. Riprova o carica un ritratto.";
        try { results=await Acquire(image,ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            message="Ricerca non disponibile. Controlla rete e servizio foto, riprova o carica una foto.";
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
            await db.Exec("DELETE FROM person_photos WHERE draft_id=$1",image.Id);
            foreach (var photo in valid)
                await db.Exec("INSERT INTO person_photos VALUES($1,$2,$3::jsonb,$4)",
                    Identity.Id(),image.Id,Encode(photo.Info),photo.Jpeg);
            message=valid[0].Info.Warning;
        }
        var state=valid.Count==0?"missing":message==""?"ready":"manual";
        await db.Exec("UPDATE person_drafts SET state=$2,note=$3,revision=revision+1 WHERE id=$1",image.Id,state,message);
        await tx.CommitAsync(ct);
    }
}
