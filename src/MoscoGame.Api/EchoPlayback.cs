using MoscoGame.Core;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private record AudioAck(string Window, string Activity, string TrackId, string State, int PositionMs,
        string? PlaybackTitle=null, string? PlaybackArtist=null);
    private record EchoKey(string Id, string Digest, string Client);

    internal static void MapEchoPlayback(WebApplication app)
    {
        app.MapPost("/api/player/poll", async (HttpContext ctx, NpgsqlDataSource pool) =>
        {
            await using var db = await pool.OpenConnectionAsync();
            var key = await AuthenticateEcho(db,ctx);
            // Older Echo services omit this header. A dash means no physical output is available.
            var output=Uri.UnescapeDataString(ctx.Request.Headers["X-Mosco-Output"].ToString());
            if(output.Length>100 || output.Any(char.IsControl)) throw Fault.Invalid("Nome uscita non valido.");
            var id = await db.Scalar("""
                UPDATE music_players SET seen=clock_timestamp(),client=$2,output_name=NULLIF($3,'') WHERE digest=$1 AND
                  (client=$2 OR client IS NULL OR seen<now()-interval '5 seconds')
                  AND EXISTS (SELECT 1 FROM echo_remotes e WHERE e.id=music_players.id AND e.expires IS NULL)
                RETURNING coalesce(room_id,'')
                """,key.Digest,key.Client,output) ?? throw Fault.Denied();
            if (id=="") return Results.Ok(new {command="idle"});
            var m = await Load(db,id,false);
            if (m.MusicPlayer!=key.Id || m.Game!="music") throw Fault.Stale();
            if (Engine.BetweenTurns(m.Phase)) return Results.Ok(new {command="idle"});
            var command = m.Phase switch
            {
                "musicStart"=>"play", "musicResume"=>"resume", "musicPause"=>"pause",
                "playing"=>"listen", "suspended" or "roundEnd" or "finished"=>"stop", _=>"paused"
            };
            return Results.Ok(new {command,m.Window,activity=m.MusicActivity,trackId=m.Card!.Id,
                acceptPlaybackTitle=command=="play" && !m.Card.MusicSubstituted,
                positionMs=Position(m,DateTimeOffset.UtcNow),
                song=new {title=m.Card.Answer,artist=m.Card.Explanation,
                    durationMs=(int)Math.Ceiling(TimeSpan.FromTicks(m.MusicAnchorTicks).TotalMilliseconds)+m.MusicPosition}});
        });
        app.MapPost("/api/player/ack", async (AudioAck ack, HttpContext ctx, Rooms rooms, NpgsqlDataSource pool) =>
        {
            await using var db = await pool.OpenConnectionAsync();
            var key = await AuthenticateEcho(db,ctx);
            await rooms.Acknowledge(db,key,ack);
            return new {accepted=true};
        });
    }

    private static bool Label(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length<=100 &&
        !s.Any(char.IsControl) && !s.Contains("://") && s.Any(char.IsLetterOrDigit);

    private static async Task<EchoKey> AuthenticateEcho(NpgsqlConnection db, HttpContext ctx)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        if (header.Length!=50 || !header.StartsWith("Bearer ",StringComparison.Ordinal)) throw Fault.Unauthorized();
        var digest = Identity.Hash(header[7..]);
        var id = await db.Scalar("SELECT p.id FROM music_players p JOIN echo_remotes e ON e.id=p.id AND e.owner_id=p.owner_id WHERE p.digest=$1 AND e.expires IS NULL",digest) ?? throw Fault.Unauthorized();
        RequestLimits.Device(ctx,digest);
        if (!Guid.TryParseExact(ctx.Request.Headers["X-Mosco-Player"].ToString(),"D",out var client)) throw Fault.Denied();
        return new(id,digest,client.ToString());
    }

    private static async Task RequireReleased(NpgsqlConnection db,string room)
    {
        if (await db.Scalar("SELECT p.id FROM music_players p JOIN echo_remotes e ON e.id=p.id WHERE p.room_id=$1",room)!=null)
            throw new Fault(409,"Attendi la conferma di stop da Echo. Se è scollegato, controlla il telecomando.");
    }

    private static async Task<List<MusicChoice>> EchoHistory(NpgsqlConnection db,Match m,string id)
    {
        if (await db.Scalar("SELECT id FROM rooms WHERE id=$1 AND tv_seen>clock_timestamp()-interval '7 seconds'",m.Id)==null)
            throw Fault.Invalid("Collega la TV prima della prova musicale.");
        await RequireEcho(db,id,m);
        return m.UsedCardKeys.Where(k=>k.StartsWith("music:",StringComparison.Ordinal))
            .TakeLast(100).Select(k=>k.Split(':'))
            .Where(k=>k.Length==3 && k[1].Length is >0 and <=100 && k[2].Length is >0 and <=100)
            .Select(k=>new MusicChoice("",k[1],k[2])).ToList();
    }

    private static async Task RequireEcho(NpgsqlConnection db,string id,Match m)
    {
        if (await db.Scalar("""
            SELECT p.id FROM music_players p JOIN echo_remotes e ON e.id=p.id
            WHERE p.id=$1 AND p.owner_id=$2 AND e.owner_id=$2 AND e.expires IS NULL AND p.output_name IS DISTINCT FROM '-'
              AND (p.room_id IS NULL OR p.room_id=$3) AND p.seen>clock_timestamp()-interval '5 seconds'
            """,id,m.OwnerId,m.Id)==null)
            throw new Fault(409,"Seleziona un telecomando Echo libero e online.");
    }

    private static async Task<Card> Acquire(NpgsqlConnection db, Match m, string id, int seconds, bool restore,
        Card? choice=null)
    {
        if (await db.Scalar("SELECT id FROM rooms WHERE id=$1 AND tv_seen>clock_timestamp()-interval '7 seconds'",m.Id)==null)
            throw Fault.Invalid("Collega la TV alla partita e attendi che sia aggiornata.");
        await EchoRemote.Reserve(db,id);
        // Voice assignment (echo_remotes.room_id) is independent of the playback lock.
        // Lock at launch, after AI or board preparation, never during configuration.
        if (await db.Exec("""
            UPDATE music_players p SET room_id=$1 FROM echo_remotes e
            WHERE p.id=$2 AND p.owner_id=$3 AND e.id=p.id AND e.owner_id=$3 AND e.expires IS NULL
              AND p.room_id IS NULL AND p.seen>clock_timestamp()-interval '5 seconds'
              AND p.output_name IS DISTINCT FROM '-'
            """,m.Id,id,m.OwnerId)!=1) throw new Fault(409,"Telecomando Echo occupato o scollegato.");
        var generated=restore ? m.Card : choice;
        // A confirmed replacement may have no artist or archive metadata.
        if (restore && generated is {Game:"music",MusicSubstituted:true}) return generated;
        if (generated is not {Game:"music"} || !Label(generated.Answer) || !Label(generated.Explanation) ||
            !(generated.Id.StartsWith("ai-",StringComparison.Ordinal) ||
              generated.SongFacts!=null && generated.Id.StartsWith("song-",StringComparison.Ordinal)))
            throw Fault.Invalid("Scegli un brano dall’archivio o con ChatGPT per Echo.");
        if (restore) return generated;
        if (!Engine.CardAvailable(m,generated)) throw Fault.Invalid("Brano già giocato.");
        m.MusicPlayer=id;
        m.MusicActivity=Identity.Id();
        m.MusicPosition=0;
        m.MusicAnchorTicks=(seconds==0 ? Engine.TrialSeconds(m,"music") : seconds)*TimeSpan.TicksPerSecond;
        return generated;
    }

    private static int Position(Match m, DateTimeOffset now)
    {
        var elapsed = m.MusicAnchorTicks-m.TotalTicks;
        if (m.Phase=="playing" && m.ClockStartedAt is {} start) elapsed+=Math.Max(0,(now-start).Ticks);
        return m.MusicPosition+(int)(Math.Max(0,elapsed)/TimeSpan.TicksPerMillisecond);
    }

    private static bool Monitoring(Match m) => m.Game=="music" && !Engine.BetweenTurns(m.Phase) && m.Phase is not ("suspended" or "finished" or "roundEnd");

    // Cold start includes session refresh, one search, then metadata confirmation.
    // Keep checking player and TV presence while both game clocks are frozen.
    private static int MusicDeadlineSeconds(string phase) => phase=="musicStart" ? 32 : 8;

    private static async Task<bool> Advance(NpgsqlConnection db,Match m,DateTimeOffset now)
    {
        if (Monitoring(m))
        {
            var heartbeat = (await db.Rows("""
                SELECT p.seen,coalesce(r.tv_seen>clock_timestamp()-interval '7 seconds',false)
                FROM music_players p JOIN rooms r ON r.id=p.room_id WHERE p.id=$1 AND r.id=$2
                """,r=>new { Seen=r.GetFieldValue<DateTimeOffset>(0), Display=r.GetBoolean(1) },
                m.MusicPlayer,m.Id)).SingleOrDefault();
            if(m.MusicPendingSince is {} since && now>=since.AddSeconds(MusicDeadlineSeconds(m.Phase)))
                return Engine.HoldMusic(m,m.Window,now);
            // The interval spent detecting an unplugged player is not listening time.
            if (heartbeat != null && heartbeat.Seen.AddSeconds(5)<=now)
                return Engine.HoldMusic(m,m.Window,heartbeat.Seen);
            if (heartbeat == null || !heartbeat.Display) return Engine.HoldMusic(m,m.Window,now);
        }
        return Engine.Tick(m,now);
    }

    private async Task Acknowledge(NpgsqlConnection db,EchoKey key,AudioAck ack)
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
        var replacing=ack.PlaybackTitle!=null || ack.PlaybackArtist!=null;
        if (replacing && (m.Phase!="musicStart" || ack.State!="playing")) throw Fault.Stale();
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
            // A different recording needs an additional moving playhead sample.
            if (ack.PositionMs<0 || Math.Abs((long)ack.PositionMs-Position(m,now))>(replacing ? 4000 : 2000))
                Engine.HoldMusic(m,m.Window,now);
            else
            {
                if (!Engine.ConfirmMusic(m,ack.Window,now,ack.PlaybackTitle,ack.PlaybackArtist)) throw Fault.Stale();
                m.MusicPosition=ack.PositionMs;
                m.MusicAnchorTicks=m.TotalTicks;
            }
        }
        await Commit(db,tx,m,"system","music-ack",Identity.Id());
    }
}
