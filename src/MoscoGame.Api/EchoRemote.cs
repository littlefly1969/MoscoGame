using System.Text.Json;
using Npgsql;

namespace MoscoGame.Api;

// Manual commands and owner pairing. Automatic playback goes through the music player protocol.
internal static class EchoRemote
{
    internal sealed record Register(string Name);
    internal sealed record Playlist(string Songs);
    internal sealed record Assign(string RoomId);
    internal sealed record Command(string Action,string? TrackId=null,string? After=null,string? OutputKey=null,bool Confirm=false,bool Compare=false);
    internal sealed record Output(string Key,string Name,bool Group,bool Current);
    internal sealed record TrackLabel(string Title,string Artist);
    internal sealed record Receipt(string RequestId,bool Accepted,string? Code=null,int RemainingMs=0,Output[]? Outputs=null,TrackLabel? Observed=null);
    private sealed record Entry(string Id,string Title,string Artist);
    private sealed record Selection(string Title,string Artist,int DurationMs=1);
    private sealed record Work(string RequestId,string Action,Selection? Song,string? After,string? OutputKey,bool Compare);
    private sealed class Channel
    {
        internal TaskCompletionSource<Work>? Listening;
        internal TaskCompletionSource<Receipt>? Result;
        internal string? Request;
        internal string? VoiceOutput;
    }
    private static readonly Lock Gate=new();
    private static readonly Dictionary<string,Channel> Channels=[];

    private static string Key(HttpContext ctx)
    {
        var header=ctx.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ",StringComparison.Ordinal) || header.Length!=50)
            throw Fault.Unauthorized();
        return Identity.Hash(header[7..]);
    }

    private static async Task<string> Authenticate(NpgsqlDataSource pool,HttpContext ctx)
    {
        await using var db=await pool.OpenConnectionAsync(ctx.RequestAborted);
        return await db.Scalar("SELECT id FROM echo_remotes WHERE digest=$1 AND expires IS NULL",Key(ctx))
            ?? throw Fault.Unauthorized();
    }

    private static bool Online(string id)
    {
        lock(Gate) return Channels.TryGetValue(id,out var ch) && (ch.Listening!=null || ch.Result!=null);
    }

    internal static string? VoiceOutput(string id)
    {
        lock(Gate) return Channels.GetValueOrDefault(id)?.VoiceOutput;
    }

    // Only the validated phone route may issue this fixed operation. Never accept
    // it via the manual command API or send arbitrary text to a connector.
    internal static async Task LaunchVoice(string id,string output,CancellationToken ct)
    {
        await Send(id,new Command("voice"),null,ct,output);
    }

    private static async Task<object> Listen(string id,string output,CancellationToken ct)
    {
        var waiting=new TaskCompletionSource<Work>(TaskCreationOptions.RunContinuationsAsynchronously);
        Channel channel;
        lock(Gate)
        {
            if (!Channels.TryGetValue(id,out var found)) Channels[id]=found=new();
            channel=found;
            if (channel.Listening!=null || channel.Result!=null) throw new Fault(409,"Telecomando occupato.");
            channel.VoiceOutput=output.Length==64 && output.All(char.IsAsciiHexDigit) ? output : null;
            channel.Listening=waiting;
        }
        try
        {
            var job=await waiting.Task.WaitAsync(TimeSpan.FromSeconds(15),ct);
            return new {job};
        }
        catch (TimeoutException) { return new {job=(Work?)null}; }
        finally
        {
            lock(Gate)
            {
                if (channel.Listening==waiting) channel.Listening=null;
                if (channel.Result==null && channel.Listening==null && Channels.GetValueOrDefault(id)==channel)
                    Channels.Remove(id);
            }
        }
    }

    // Serialize a manual request with game acquisition, without blocking the player's heartbeats.
    internal static async Task Reserve(NpgsqlConnection db,string id)
    {
        if(await db.Scalar("SELECT 'ok'::text WHERE pg_try_advisory_xact_lock(hashtextextended($1, 8471))",id)!=null)
        {
            lock(Gate) if(!ManualCommands.Contains(id)) return;
        }
        throw new Fault(409,"Comando Echo in corso. Attendi la conferma prima di riprovare.");
    }

    // The single API instance owns the connectors. Transfer the exclusion from the
    // short transaction to a per-device lease before returning the database connection.
    private static readonly HashSet<string> ManualCommands=[];
    private sealed class ManualLease(string id) : IDisposable
    {
        private bool held;
        public void Claim()
        {
            lock(Gate)
            {
                if(!ManualCommands.Add(id)) throw Fault.Stale();
                held=true;
            }
        }
        public void Dispose()
        {
            lock(Gate) if(held) ManualCommands.Remove(id);
        }
    }

    private static Selection? ValidateCommand(Command input,string catalog)
    {
        if(input.Compare && input.Action is not ("track" or "advance"))throw Fault.Invalid("Confronto non disponibile.");
        Selection? song=null;
        if(input.Action=="select")
        {
            if(!input.Confirm || !Guid.TryParseExact(input.OutputKey,"N",out _) || input.TrackId!=null || input.After!=null)
                throw Fault.Invalid("Seleziona e conferma un’uscita disponibile.");
        }
        else if(input.OutputKey!=null || input.Confirm)throw Fault.Invalid("Comando audio non valido.");
        else if(input.Action is "track" or "advance")
        {
            if(string.IsNullOrEmpty(input.TrackId) ||
                (input.Action=="advance" ? input.After?.Length!=32 : input.After!=null))
                throw Fault.Invalid("Selezione del brano non valida.");
            var track=JsonSerializer.Deserialize<Entry[]>(catalog,Db.Json)?.FirstOrDefault(t=>t.Id==input.TrackId)
                ?? throw new Fault(409,"Brano non presente nella lista salvata. Aggiorna Echo.");
            song=new(track.Title,track.Artist);
        }
        else if(input.Action is not ("outputs" or "play" or "pause" or "next" or "previous") || input.TrackId!=null || input.After!=null)
            throw Fault.Invalid("Comando audio non valido.");
        return song;
    }

    private static string Failure(string? code) => code switch
    {
        "outputs" => "Impossibile leggere le uscite Alexa. Controlla la sessione Amazon.",
        "stale" => "Uscita scaduta, modificata o offline. Riapri Cambia uscita.",
        "unavailable" => "Uscita non disponibile. Seleziona un Echo online con Cambia uscita.",
        "storage" => "Salvataggio non riuscito. Verifica il volume del profilo Echo.",
        "busy" => "Echo impegnato nella prova. Riprova quando è libero.",
        "provider" => "Amazon Music non disponibile. Controlla il servizio musicale dell’account Alexa.",
        "search" => "Alexa non ha convalidato la ricerca. Controlla titolo e artista.",
        "launch" => "Alexa ha rifiutato l’avvio del brano. Controlla l’uscita e il servizio musicale.",
        "auth" => "Sessione Amazon rifiutata. Verifica il collegamento Echo.",
        "group" => "L’audio è su un altro gruppo. Verifica l’uscita selezionata.",
        "different" => "Alexa sta riproducendo un altro titolo o artista. Controlla la versione su Amazon Music.",
        "muted" => "Volume a zero o audio disattivato. Controlla il volume dell’Echo.",
        "source" => "La sorgente attiva non è Amazon Music.",
        "metadata" => "Alexa non ha fornito tutti i dati del brano. Verifica la riproduzione nell’app.",
        "state" => "Alexa non ha confermato la riproduzione. Controlla lo stato del lettore.",
        "restart" => "Il brano è già in corso. Alexa non ha confermato un nuovo avvio.",
        "changed" => "Sequenza interrotta. Il lettore è in pausa o il brano è cambiato.",
        "timeout" => "Tempo scaduto. Verifica l’audio sull’Echo prima di riprovare.",
        "network" => "Connessione ad Alexa interrotta. Verifica l’audio prima di riprovare.",
        _ => "Comando non confermato. Controlla l’Echo."
    };

    private static bool DisplayLabel(string? value) =>
        value is {Length: >0 and <=256} && value.Any(char.IsLetterOrDigit) &&
        !value.Contains("://") && !value.Any(c=>char.IsControl(c) ||
            char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format);

    private static async Task<object> Send(string id,Command input,Selection? song,CancellationToken ct,string? voiceOutput=null)
    {
        var response=new TaskCompletionSource<Receipt>(TaskCreationOptions.RunContinuationsAsynchronously);
        Channel channel;
        lock(Gate)
        {
            if (!Channels.TryGetValue(id,out var current) || current.Listening==null || current.Result!=null)
                throw new Fault(409,"Echo non disponibile o occupato. Aggiorna lo stato.");
            if(voiceOutput!=null && current.VoiceOutput!=voiceOutput) throw Fault.Stale();
            channel=current;
            channel.Result=response;
            channel.Request=Identity.Id();
            channel.Listening.TrySetResult(new(channel.Request,input.Action,song,input.After,input.OutputKey,input.Compare));
            channel.Listening=null;
        }
        try
        {
            // Native worker: up to 4 s for transition, 6 s for search, 15 s for confirmation.
            var result=await response.Task.WaitAsync(TimeSpan.FromSeconds(voiceOutput!=null?4:song==null?9:28),ct);
            // Only the owner who requested this audition receives a comparison.
            // Never route it through a room, persistent state or generic error logs.
            if(!result.Accepted && song!=null && input.Compare && result.Code=="different" &&
                result.Observed is {} observed && DisplayLabel(observed.Title) && DisplayLabel(observed.Artist))
                return new {accepted=false,code="different",observed};
            if (!result.Accepted)
                throw new Fault(503,result.Code==null && input.Action is ("outputs" or "select" or "track" or "advance")
                    ? "Aggiorna il connettore Echo .NET per usare questa funzione." : Failure(result.Code));
            if (input.Action=="outputs")
            {
                if(result.Code!="outputs" || result.Outputs is not {Length: <=128} outputs ||
                    outputs.Any(x=>x==null || !Guid.TryParseExact(x.Key,"N",out _) ||
                        x.Name is not {Length: >0 and <=80} || x.Name.Any(char.IsControl)))
                    throw new Fault(503,"Elenco delle uscite non valido. Aggiorna il connettore Echo.");
                return new {accepted=true,outputs};
            }
            if (input.Action=="select" && result.Code!="selected")
                throw new Fault(503,"Cambio non confermato. Aggiorna le uscite.");
            if (song==null) return new {accepted=true};
            bool waiting=input.Action=="advance" && result.Code=="waiting";
            if ((!waiting && result.Code!="verified") || result.RemainingMs is <1 or >3600000)
                throw new Fault(503,"Il connettore non ha verificato il brano. Controlla la versione del servizio Echo.");
            return new {accepted=true,waiting,session=waiting?input.After:result.RequestId,remainingMs=result.RemainingMs};
        }
        catch(TimeoutException) { throw new Fault(504,"Esito sconosciuto. Controlla l’Echo prima di riprovare."); }
        finally
        {
            lock(Gate)
                if (channel.Result==response && Channels.GetValueOrDefault(id)==channel) Channels.Remove(id);
        }
    }

    internal static void Map(WebApplication app)
    {
        app.MapGet("/api/echo",async (HttpContext c,Identity auth,NpgsqlDataSource pool,AlexaRequests skill)=>{
            var owner=await auth.Authenticate(c);
            await using var db=await pool.OpenConnectionAsync();
            return await db.Rows("""
                SELECT e.id,e.name,coalesce(e.room_id,''),e.expires IS NOT NULL,coalesce(e.expires<=now(),false),
                    p.room_id IS NOT NULL,coalesce(p.tracks,'[]'::jsonb)::text,e.voice_key IS NOT NULL,e.voice_output
                FROM echo_remotes e LEFT JOIN music_players p ON p.id=e.id WHERE e.owner_id=$1 ORDER BY e.name
                """,r=>{
                    var tracks=JsonSerializer.Deserialize<Entry[]>(r.GetString(6),Db.Json) ?? [];
                    return new {id=r.GetString(0),name=r.GetString(1),roomId=r.GetString(2),
                    skillEnabled=skill.Enabled,voicePaired=r.GetBoolean(7),
                    voiceReady=VoiceOutput(r.GetString(0)) is {} output && (r.IsDBNull(8)||r.GetString(8)==output),
                    pending=r.GetBoolean(3),expired=r.GetBoolean(4),playing=r.GetBoolean(5),tracks,
                    songs=string.Join("\n",tracks.Select(t=>t.Title+" - "+t.Artist)),online=Online(r.GetString(0))};
                },owner.Id);
        });
        app.MapPost("/api/echo",async (Register input,HttpContext c,Identity auth,NpgsqlDataSource pool)=>{
            var owner=await auth.Authenticate(c);
            var name=input.Name?.Trim()??"";
            if (name.Length is <1 or >32 || name.Any(char.IsControl)) throw Fault.Invalid("Nome Echo non valido.");
            var id=Identity.Id();
            var token=Identity.Secret();
            await using var db=await pool.OpenConnectionAsync();
            await using var tx=await db.BeginTransactionAsync();
            await db.Exec("SELECT id FROM accounts WHERE id=$1 FOR UPDATE",owner.Id);
            if (await db.Exec("""
                INSERT INTO echo_remotes(id,owner_id,name,digest,expires)
                SELECT $1,$2,$3,$4,now()+interval '10 minutes'
                WHERE (SELECT count(*) FROM echo_remotes WHERE owner_id=$2)<16 ON CONFLICT DO NOTHING
                """,id,owner.Id,name,Identity.Hash(token))!=1)
                throw new Fault(409,"Nome già usato o limite di Echo raggiunto.");
            await tx.CommitAsync();
            return new {id,token};
        });
        app.MapPost("/api/echo/identify",async (HttpContext c,NpgsqlDataSource pool)=>{
            await using var db=await pool.OpenConnectionAsync();
            var rows=await db.Rows("""
                SELECT a.name,e.name FROM echo_remotes e JOIN accounts a ON e.owner_id=a.id
                WHERE e.digest=$1 AND e.expires>now()
                """,r=>new {owner=r.GetString(0),name=r.GetString(1)},Key(c));
            return rows.SingleOrDefault()??throw Fault.Unauthorized();
        });
        app.MapPost("/api/echo/activate",async (HttpContext c,NpgsqlDataSource pool)=>{
            var token=Identity.Secret();
            await using var db=await pool.OpenConnectionAsync();
            await using var tx=await db.BeginTransactionAsync();
            var id=await db.Scalar("UPDATE echo_remotes SET digest=$1,expires=NULL WHERE digest=$2 AND expires>now() RETURNING id",
                Identity.Hash(token),Key(c))??throw Fault.Unauthorized();
            if (await db.Exec("""
                INSERT INTO music_players(id,owner_id,name,digest)
                SELECT id,owner_id,'Echo · '||name,digest FROM echo_remotes WHERE id=$1 ON CONFLICT DO NOTHING
                """,id)!=1) throw new Fault(409,"Usa un nome Echo diverso.");
            await tx.CommitAsync();
            return new {token};
        });
        app.MapPost("/api/echo/listen",async (HttpContext c,NpgsqlDataSource pool)=>
            await Listen(await Authenticate(pool,c),c.Request.Headers["X-Mosco-Voice"].ToString(),c.RequestAborted));
        app.MapPost("/api/echo/ack",async (Receipt input,HttpContext c,NpgsqlDataSource pool)=>{
            var id=await Authenticate(pool,c);
            lock(Gate)
            {
                if (!Channels.TryGetValue(id,out var ch) || ch.Request!=input.RequestId || ch.Result==null)
                    throw Fault.Stale();
                Channels.Remove(id);
                ch.Result.TrySetResult(input);
            }
            return new {ok=true};
        });
        app.MapPost("/api/echo/{id}/songs",async (string id,Playlist input,HttpContext c,Identity auth,NpgsqlDataSource pool)=>{
            var owner=await auth.Authenticate(c);
            if (input.Songs==null || input.Songs.Length>22000) throw Fault.Invalid("Elenco troppo lungo.");
            var lines=input.Songs.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            if (lines.Length>100) throw Fault.Invalid("Inserisci fino a 100 brani.");
            var tracks=new List<object>();
            var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines)
            {
                var parts=line.Split(" - ",2,StringSplitOptions.TrimEntries);
                if (parts.Length!=2 || !known.Add(line) || parts.Any(x=>x.Length is <1 or >100 ||
                    x.Contains("://") || x.Contains(" - ") || x.Any(char.IsControl) || !x.Any(char.IsLetterOrDigit)))
                    throw Fault.Invalid("Una riga per canzone, senza duplicati. Usa Titolo - Artista.");
                // The worker verifies actual duration on the selected Echo before starting the timer.
                tracks.Add(new {title=parts[0],artist=parts[1],durationMs=3600000,
                    id=Identity.Hash(id+"\n"+parts[0]+"\n"+parts[1])});
            }
            await using var db=await pool.OpenConnectionAsync();
            if (await db.Exec("""
                UPDATE music_players p SET tracks=$1::jsonb WHERE p.id=$2 AND p.owner_id=$3 AND p.room_id IS NULL
                AND EXISTS (SELECT 1 FROM echo_remotes e WHERE e.id=p.id)
                """,System.Text.Json.JsonSerializer.Serialize(tracks),id,owner.Id)!=1)
                throw new Fault(409,"Echo non disponibile o in uso.");
            return new {count=tracks.Count};
        });
        app.MapPost("/api/echo/{id}/command",async (string id,Command input,HttpContext c,Identity auth,NpgsqlDataSource pool)=>{
            var owner=await auth.Authenticate(c);
            Selection? song;
            using var lease=new ManualLease(id);
            await using(var db=await pool.OpenConnectionAsync(c.RequestAborted))
            await using(var tx=await db.BeginTransactionAsync(c.RequestAborted))
            {
                await Reserve(db,id);
                var catalog=await db.Scalar("""
                    SELECT p.tracks::text FROM echo_remotes e JOIN music_players p ON p.id=e.id
                    WHERE e.id=$1 AND e.owner_id=$2 AND p.room_id IS NULL
                    """,id,owner.Id) ?? throw Fault.Denied();
                song=ValidateCommand(input,catalog);
                lease.Claim();
                await tx.CommitAsync(c.RequestAborted);
            }
            return await Send(id,input,song,c.RequestAborted);
        });
        app.MapPost("/api/echo/{id}/assign",async (string id,Assign input,HttpContext c,Identity auth,NpgsqlDataSource pool)=>{
            var owner=await auth.Authenticate(c);
            await using var db=await pool.OpenConnectionAsync();
            if (await db.Exec("""
                UPDATE echo_remotes SET room_id=NULLIF($1,'') WHERE owner_id=$2 AND id=$3 AND expires IS NULL
                AND EXISTS (SELECT 1 FROM music_players p WHERE p.id=$3 AND p.room_id IS NULL FOR UPDATE)
                AND ($1='' OR EXISTS (SELECT 1 FROM rooms WHERE id=$1 AND owner_id=$2 AND NOT lab))
                """,input.RoomId??"",owner.Id,id)!=1) throw Fault.Denied();
            c.RequestServices.GetRequiredService<AlexaSkill>().Forget(id);
            return new {ok=true};
        });
        app.MapPost("/api/echo/{id}/revoke",async (string id,HttpContext c,Identity auth,NpgsqlDataSource pool)=>{
            var owner=await auth.Authenticate(c);
            await using var db=await pool.OpenConnectionAsync();
            await using var tx=await db.BeginTransactionAsync();
            if (await db.Exec("DELETE FROM echo_remotes WHERE id=$1 AND owner_id=$2",id,owner.Id)!=1)
                throw Fault.Denied();
            await db.Exec("DELETE FROM music_players WHERE id=$1 AND owner_id=$2",id,owner.Id);
            await tx.CommitAsync();
            lock(Gate)
            {
                if (Channels.Remove(id,out var ch))
                {
                    ch.Listening?.TrySetException(Fault.Unauthorized());
                    ch.Result?.TrySetResult(new("",false));
                }
            }
            c.RequestServices.GetRequiredService<AlexaSkill>().Forget(id);
            return new {revoked=true};
        });
    }
}
