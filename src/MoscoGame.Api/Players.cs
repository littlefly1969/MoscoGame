using MoscoGame.Core;
using Npgsql;
using System.Security.Cryptography;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private record Track(string Title, string Artist, int DurationMs, string Id = "");
    private record Catalog(Track[] Tracks);
    private record AudioAck(string Window, string Activity, string TrackId, string State, int PositionMs);
    private record PlayerKey(string Id, string Digest, string Client);

    internal static void MapPlayers(WebApplication app)
    {
        app.MapGet("/api/players", async (Identity auth, HttpContext ctx, NpgsqlDataSource pool) =>
        {
            var owner = await auth.Authenticate(ctx);
            await using var db = await pool.OpenConnectionAsync();
            return await db.Rows("""
                SELECT id,name,coalesce(seen>now()-interval '5 seconds',false),coalesce(room_id,''),jsonb_array_length(tracks),
                       (SELECT coalesce(e.room_id,'') FROM echo_remotes e WHERE e.id=music_players.id)
                FROM music_players WHERE owner_id=$1 ORDER BY name
                """, r=>new {id=r.GetString(0),name=r.GetString(1),online=r.GetBoolean(2),
                    roomId=r.GetString(3),tracks=r.GetInt32(4),echoRoom=r.IsDBNull(5)?null:r.GetString(5)},owner.Id);
        });
        app.MapPost("/api/players", async (ControllerName body, Identity auth, HttpContext ctx, NpgsqlDataSource pool) =>
        {
            var owner = await auth.Authenticate(ctx);
            var name = body.Name?.Trim() ?? "";
            if (name.Length is <1 or >32 || name.Any(char.IsControl)) throw Fault.Invalid("Nome lettore non valido.");
            await using var db = await pool.OpenConnectionAsync();
            await using var tx = await db.BeginTransactionAsync();
            await db.Exec("SELECT id FROM accounts WHERE id=$1 FOR UPDATE",owner.Id);
            var id = Identity.Id();
            var token = Identity.Secret();
            if (await db.Exec("""
                INSERT INTO music_players(id,owner_id,name,digest)
                SELECT $1,$2,$3,$4 WHERE (SELECT count(*) FROM music_players WHERE owner_id=$2)<16
                ON CONFLICT DO NOTHING
                """,id,owner.Id,name,Identity.Hash(token)) != 1)
                throw new Fault(409,"Nome già usato o limite di 16 lettori raggiunto.");
            await tx.CommitAsync();
            return new {id,token};
        });
        app.MapPost("/api/players/{id}/revoke", async (string id, Identity auth, HttpContext ctx, NpgsqlDataSource pool) =>
        {
            var owner = await auth.Authenticate(ctx);
            await using var db = await pool.OpenConnectionAsync();
            if (await db.Exec("DELETE FROM music_players WHERE id=$1 AND owner_id=$2 AND NOT EXISTS (SELECT 1 FROM echo_remotes WHERE id=$1)",id,owner.Id)!=1)
                throw Fault.Denied();
            return new {revoked=true};
        });
        app.MapPost("/api/player/catalog", async (Catalog input, HttpContext ctx, NpgsqlDataSource pool) =>
        {
            await using var db = await pool.OpenConnectionAsync();
            var key = await AuthenticatePlayer(db,ctx);
            if (await db.Scalar("SELECT id FROM echo_remotes WHERE id=$1",key.Id)!=null) throw Fault.Denied();
            if (input.Tracks is not {Length: >=1 and <=100}) throw Fault.Invalid("Seleziona da 1 a 100 brani.");
            var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var tracks = new List<Track>();
            foreach (var t in input.Tracks)
            {
                if (t == null || !Label(t.Title) || !Label(t.Artist) || t.DurationMs is <30000 or >3600000 ||
                    !titles.Add(t.Title.Trim()+"\n"+t.Artist.Trim()))
                    throw Fault.Invalid("Controlla titolo, artista, durata e duplicati.");
                // Stable only for this reader and these metadata. No file or path leaves the reader.
                var id = Identity.Hash($"{key.Digest}\n{t.Title.Trim()}\n{t.Artist.Trim()}\n{t.DurationMs}");
                tracks.Add(new(t.Title.Trim(),t.Artist.Trim(),t.DurationMs,id));
            }
            if (await db.Exec("""
                UPDATE music_players p SET client=$2,tracks=$3::jsonb,seen=clock_timestamp()
                WHERE digest=$1 AND (client IS NULL OR client=$2 OR seen<now()-interval '5 seconds')
                  AND (room_id IS NULL OR EXISTS (
                    SELECT 1 FROM rooms r WHERE r.id=p.room_id
                      AND r.state->>'phase' IN ('suspended','roundEnd','finished')
                      AND p.tracks=$3::jsonb))
                """,key.Digest,key.Client,JsonSerializer.Serialize(tracks,Db.Json))!=1)
                throw new Fault(409,"Lettore occupato. Ferma prima la sessione precedente.");
            return new {ids=tracks.Select(t=>t.Id)};
        });
        app.MapPost("/api/player/poll", async (HttpContext ctx, NpgsqlDataSource pool) =>
        {
            await using var db = await pool.OpenConnectionAsync();
            var key = await AuthenticatePlayer(db,ctx);
            var id = await db.Scalar("""
                UPDATE music_players SET seen=clock_timestamp(),client=$2 WHERE digest=$1 AND
                  (client=$2 OR ((client IS NULL OR seen<now()-interval '5 seconds')
                    AND EXISTS (SELECT 1 FROM echo_remotes e WHERE e.id=music_players.id)))
                RETURNING coalesce(room_id,'')
                """,key.Digest,key.Client) ?? throw Fault.Denied();
            if (id=="") return Results.Ok(new {command="idle"});
            var m = await Load(db,id,false);
            if (m.MusicPlayer!=key.Id || m.Game!="music") throw Fault.Stale();
            var command = m.Phase switch
            {
                "musicStart"=>"play", "musicResume"=>"resume", "musicPause"=>"pause",
                "playing"=>"listen", "suspended" or "roundEnd" or "finished"=>"stop", _=>"paused"
            };
            var echo=await db.Scalar("SELECT id FROM echo_remotes WHERE id=$1",key.Id)!=null;
            return Results.Ok(new {command,m.Window,activity=m.MusicActivity,trackId=m.Card!.Id,
                positionMs=Position(m,DateTimeOffset.UtcNow),
                song=!echo ? null : new {title=m.Card.Answer,artist=m.Card.Explanation,
                    durationMs=(int)Math.Ceiling(TimeSpan.FromTicks(m.MusicAnchorTicks).TotalMilliseconds)+m.MusicPosition}});
        });
        app.MapPost("/api/player/ack", async (AudioAck ack, HttpContext ctx, Rooms rooms, NpgsqlDataSource pool) =>
        {
            await using var db = await pool.OpenConnectionAsync();
            var key = await AuthenticatePlayer(db,ctx);
            await rooms.Acknowledge(db,key,ack);
            return new {accepted=true};
        });
    }

    private static bool Label(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length<=100 &&
        !s.Any(char.IsControl) && !s.Contains("://") && s.Any(char.IsLetterOrDigit);

    private static async Task<PlayerKey> AuthenticatePlayer(NpgsqlConnection db, HttpContext ctx)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        if (header.Length!=50 || !header.StartsWith("Bearer ",StringComparison.Ordinal)) throw Fault.Unauthorized();
        var digest = Identity.Hash(header[7..]);
        var id = await db.Scalar("SELECT id FROM music_players WHERE digest=$1",digest) ?? throw Fault.Unauthorized();
        RequestLimits.Device(ctx,digest);
        if (!Guid.TryParseExact(ctx.Request.Headers["X-Mosco-Player"].ToString(),"D",out var client)) throw Fault.Denied();
        return new(id,digest,client.ToString());
    }

    private static async Task RequireReleased(NpgsqlConnection db,string room)
    {
        if (await db.Scalar("SELECT id FROM music_players WHERE room_id=$1",room)!=null)
            throw new Fault(409,"Attendi lo stop del lettore. Se è scollegato, fermalo e revocalo in regia.");
    }

    private static List<Card> Playable(Match m,Track[] tracks,int seconds)
    {
        if (seconds==0) seconds=m.Timings.Find(t=>t.Game=="music")?.Seconds ?? 30;
        var valid = tracks.Where(t=>t.DurationMs>=seconds*1000L)
            .Select(t=>new Card{Id=t.Id,Game="music",Answer=t.Title,Explanation=t.Artist,Prompt="Ascolta il brano"})
            .Where(c=>Engine.CardAvailable(m,c)).ToList();
        if (valid.Count==0) throw Fault.Invalid("Nessun brano nuovo abbastanza lungo. Cambia durata o catalogo.");
        return valid;
    }

    private static async Task<List<MusicChoice>> Choices(NpgsqlConnection db,Match m,string id,int seconds,bool echoSong=false)
    {
        if (await db.Scalar("SELECT id FROM rooms WHERE id=$1 AND tv_seen>clock_timestamp()-interval '7 seconds'",m.Id)==null)
            throw Fault.Invalid("Collega la TV prima della prova musicale.");
        if (echoSong)
        {
            await RequireEcho(db,id,m);
            // No saved playlist, device IDs or unrelated card content in this job.
            return m.UsedCardKeys.Where(k=>k.StartsWith("music:",StringComparison.Ordinal))
                .TakeLast(100).Select(k=>k.Split(':'))
                .Where(k=>k.Length==3 && k[1].Length is >0 and <=100 && k[2].Length is >0 and <=100)
                .Select(k=>new MusicChoice("",k[1],k[2])).ToList();
        }
        var catalog=await db.Scalar("""
            SELECT tracks::text FROM music_players WHERE id=$1 AND owner_id=$2 AND (room_id IS NULL OR room_id=$3)
              AND seen>clock_timestamp()-interval '5 seconds'
              AND NOT EXISTS (SELECT 1 FROM echo_remotes WHERE id=$1 AND room_id IS DISTINCT FROM $3)
            """,id,m.OwnerId,m.Id) ?? throw new Fault(409,"Lettore occupato o scollegato.");
        var tracks=JsonSerializer.Deserialize<Track[]>(catalog,Db.Json)!;
        return Playable(m,tracks,seconds).Select(c=>new MusicChoice(c.Id,c.Answer,c.Explanation)).ToList();
    }

    private static async Task RequireEcho(NpgsqlConnection db,string id,Match m)
    {
        if (await db.Scalar("""
            SELECT p.id FROM music_players p JOIN echo_remotes e ON e.id=p.id
            WHERE p.id=$1 AND p.owner_id=$2 AND e.owner_id=$2 AND e.room_id=$3 AND e.expires IS NULL
              AND (p.room_id IS NULL OR p.room_id=$3) AND p.seen>clock_timestamp()-interval '5 seconds'
            """,id,m.OwnerId,m.Id)==null)
            throw new Fault(409,"Seleziona un Echo online assegnato a questa partita.");
    }

    private static async Task<Card> Acquire(NpgsqlConnection db, Match m, string id, int seconds, bool restore,
        Card? choice=null,bool echoSong=false)
    {
        if (await db.Scalar("SELECT id FROM rooms WHERE id=$1 AND tv_seen>clock_timestamp()-interval '7 seconds'",m.Id)==null)
            throw Fault.Invalid("Collega la TV alla partita e attendi che sia aggiornata.");
        await EchoRemote.Reserve(db,id);
        var catalog = await db.Scalar("""
            UPDATE music_players SET room_id=$1 WHERE id=$2 AND owner_id=$3 AND room_id IS NULL
                AND seen>clock_timestamp()-interval '5 seconds'
                AND NOT EXISTS (SELECT 1 FROM echo_remotes WHERE id=$2 AND room_id IS DISTINCT FROM $1)
                RETURNING tracks::text
            """,m.Id,id,m.OwnerId) ?? throw new Fault(409,"Lettore occupato o scollegato.");
        var tracks = JsonSerializer.Deserialize<Track[]>(catalog,Db.Json)!;
        // The player row is locked. Recheck assignment after inference or board prefetch.
        var generated=restore ? m.Card : choice;
        var remoteSong=generated?.Id.StartsWith("ai-",StringComparison.Ordinal)==true ||
            generated?.SongFacts!=null && generated.Id.StartsWith("song-",StringComparison.Ordinal);
        if (echoSong || (restore && remoteSong)) await RequireEcho(db,id,m);
        if (restore && !remoteSong)
        {
            if (!tracks.Any(t=>t.Id==m.Card?.Id && t.Title==m.Card.Answer && t.Artist==m.Card.Explanation))
                throw Fault.Invalid("Il brano originale non è più disponibile. Proponi l’annullamento.");
            return m.Card!;
        }
        if (restore || (echoSong && choice!=null))
        {
            if (!remoteSong || generated is not {Game:"music"} || !Label(generated.Answer) || !Label(generated.Explanation))
                throw Fault.Invalid("Brano Echo non valido.");
            if (restore) return generated;
            if (!Engine.CardAvailable(m,generated)) throw Fault.Invalid("Brano già giocato.");
        }
        m.MusicPlayer=id;
        m.MusicActivity=Identity.Id();
        m.MusicPosition=0;
        m.MusicAnchorTicks=(seconds==0 ? m.Timings.Find(t=>t.Game=="music")?.Seconds ?? 30 : seconds)*TimeSpan.TicksPerSecond;
        if (echoSong && choice!=null) return choice;
        if (echoSong && tracks.Length==0)
            throw new Fault(503,"ChatGPT non ha fornito un brano valido e la lista Echo di riserva è vuota.");
        var valid=Playable(m,tracks,seconds);
        if (choice!=null)
        {
            var track=valid.Find(c=>c.Id==choice.Id) ??
                throw new Fault(409,"Il catalogo del lettore è cambiato. Riprova con il catalogo aggiornato.");
            track.SongFacts=choice.SongFacts;
            return track;
        }
        return valid[RandomNumberGenerator.GetInt32(valid.Count)];
    }

    private static int Position(Match m, DateTimeOffset now)
    {
        var elapsed = m.MusicAnchorTicks-m.TotalTicks;
        if (m.Phase=="playing" && m.ClockStartedAt is {} start) elapsed+=Math.Max(0,(now-start).Ticks);
        return m.MusicPosition+(int)(Math.Max(0,elapsed)/TimeSpan.TicksPerMillisecond);
    }

    private static bool Monitoring(Match m) => m.Game=="music" && !Engine.BetweenTurns(m.Phase) && m.Phase is not ("suspended" or "finished" or "roundEnd");

    // Allow time for the request, Alexa's 15 s confirmation and delivery of the ack.
    // The usual liveness checks continue to apply during musicStart.
    private static int MusicDeadlineSeconds(string phase,bool echo) => phase switch
    {
        "musicPause" => 2,
        "musicStart" when echo => 25,
        _ => 8
    };

    private static async Task<bool> Advance(NpgsqlConnection db,Match m,DateTimeOffset now)
    {
        if (Monitoring(m))
        {
            var heartbeat = (await db.Rows("""
                SELECT p.seen,coalesce(r.tv_seen>clock_timestamp()-interval '7 seconds',false),
                       EXISTS(SELECT 1 FROM echo_remotes WHERE id=p.id)
                FROM music_players p JOIN rooms r ON r.id=p.room_id WHERE p.id=$1 AND r.id=$2
                """,r=>new { Seen=r.GetFieldValue<DateTimeOffset>(0), Display=r.GetBoolean(1), Echo=r.GetBoolean(2) },
                m.MusicPlayer,m.Id)).SingleOrDefault();
            if(m.MusicPendingSince is {} since && now>=since.AddSeconds(MusicDeadlineSeconds(m.Phase,heartbeat?.Echo==true)))
                return Engine.HoldMusic(m,m.Window,now);
            // The interval spent detecting an unplugged player is not listening time.
            if (heartbeat != null && heartbeat.Seen.AddSeconds(5)<=now)
                return Engine.HoldMusic(m,m.Window,heartbeat.Seen);
            if (heartbeat == null || !heartbeat.Display) return Engine.HoldMusic(m,m.Window,now);
        }
        return Engine.Tick(m,now);
    }

    private async Task Acknowledge(NpgsqlConnection db,PlayerKey key,AudioAck ack)
    {
        var id = await db.Scalar("SELECT room_id FROM music_players WHERE digest=$1 AND client=$2",
            key.Digest,key.Client) ?? throw Fault.Stale();
        await using var tx = await db.BeginTransactionAsync();
        var m = await Load(db,id,true);
        // Same lock order as Acquire. Never act on a previous activity's acknowledgement.
        if (m.Game!="music" || m.MusicPlayer!=key.Id || m.MusicActivity!=ack.Activity ||
            m.Window!=ack.Window || m.Card?.Id!=ack.TrackId || await db.Scalar("""
                SELECT id FROM music_players WHERE digest=$1 AND client=$2 AND room_id=$3 FOR UPDATE
                """,key.Digest,key.Client,id)==null) throw Fault.Stale();
        var now = DateTimeOffset.UtcNow;
        if (ack.State=="stopped" && !Monitoring(m))
        {
            await db.Exec("UPDATE music_players SET room_id=NULL WHERE id=$1",key.Id);
            await tx.CommitAsync();
            return;
        }
        if (await Advance(db,m,now))
        {
            await Commit(db,tx,m,"system","tick",Identity.Id());
            throw Fault.Stale();
        }
        if (ack.State=="failed")
        {
            if (!Engine.HoldMusic(m,m.Window,now)) throw Fault.Stale();
        }
        else
        {
            if ((m.Phase,ack.State) is not (("musicStart" or "musicResume","playing") or ("musicPause","paused")))
                throw Fault.Stale();
            if (ack.PositionMs<0 || Math.Abs((long)ack.PositionMs-Position(m,now))>2000)
                Engine.HoldMusic(m,m.Window,now);
            else
            {
                if (!Engine.ConfirmMusic(m,ack.Window,now)) throw Fault.Stale();
                m.MusicPosition=ack.PositionMs;
                m.MusicAnchorTicks=m.TotalTicks;
            }
        }
        await Commit(db,tx,m,"system","music-ack",Identity.Id());
    }
}
