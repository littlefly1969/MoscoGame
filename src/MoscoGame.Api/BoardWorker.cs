using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

// A single active process owns the database lease. Keep the queue durable and
// bound concurrency independently of the clock and the number of open rooms.
public sealed class BoardWorker(NpgsqlDataSource pool, Rooms rooms, ILogger<BoardWorker> log):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromMilliseconds(400));
        var active=new Dictionary<string,Task>();
        while(await timer.WaitForNextTickAsync(ct))
        {
            foreach(var key in active.Where(p=>p.Value.IsCompleted).Select(p=>p.Key).ToArray()) active.Remove(key);
            if(active.Count>=4) continue;
            try
            {
                await using var db=await pool.OpenConnectionAsync(ct);
                var jobs=await db.Rows("""
                    SELECT j.room_id,j.ticket FROM board_jobs j JOIN rooms r ON r.id=j.room_id
                    WHERE payload IS NULL AND r.state->>'phase'<>'suspended' ORDER BY queued LIMIT 8
                    """,r=>(Room:r.GetString(0),Ticket:r.GetString(1)));
                foreach(var job in jobs)
                {
                    if(active.Count>=4) break;
                    if(!active.ContainsKey(job.Room)) active[job.Room]=Run(job.Room,job.Ticket,ct);
                }
            }
            catch(Exception e) when(!ct.IsCancellationRequested)
            {
                log.LogError(e,"Coda tabellone non disponibile.");
                await Task.Delay(2000,ct);
            }
        }
    }

    private async Task Run(string room,string ticket,CancellationToken ct)
    {
        try { await rooms.Prefetch(room,ticket,ct); }
        catch(Exception ex) when(!ct.IsCancellationRequested) { log.LogWarning(ex,"Preparazione tabellone interrotta."); }
    }
}

public sealed partial class Rooms
{

    private static async Task QueueTurn(NpgsqlConnection db,Match m)
    {
        if(m.Board is not {} board) return;
        if(m.Phase=="finished" || m.Turn>=board.Schedule.Count || m.Phase=="boardBlocked")
        {
            await db.Exec("DELETE FROM board_jobs WHERE room_id=$1",m.Id);
            return;
        }
        await db.Exec("""
            INSERT INTO board_jobs(room_id,slot,game,ticket) VALUES($1,$2,$3,$4)
            ON CONFLICT(room_id) DO UPDATE SET slot=$2,game=$3,ticket=$4,payload=NULL,morph_frames=NULL,queued=now()
            WHERE board_jobs.slot<>$2 OR board_jobs.game<>$3
            """,m.Id,m.Turn,board.Schedule[m.Turn],Identity.Id());
    }

    internal async Task Prefetch(string id,string ticket,CancellationToken ct)
    {
        string payload;
        try
        {
            Match m;
            PartyProfile profile;
            Settings settings;
            List<MusicChoice> choices=[];
            string game;
            bool echoSong;
            await using(var db=await pool.OpenConnectionAsync(ct))
            {
                m=await Load(db,id,false);
                if(m.Board is not {} b || m.Turn>=b.Schedule.Count ||
                    await db.Scalar("SELECT ticket FROM board_jobs WHERE room_id=$1 AND ticket=$2",id,ticket)==null) return;
                game=b.Schedule[m.Turn];
                profile=ApplyGuide((await ReadDeck(db,m)).Profile,Selection(b,game));
                if(game!="morph" && Selection(b,game).Mode=="deck")
                {
                    // Selection is inexpensive. Keep only a source marker while waiting for the teams.
                    var marker=new Preparation(new(profile,UsesSongSheet(b,game) ? SongSource() : ArchiveSource(),[]),null);
                    await db.Exec("UPDATE board_jobs SET payload=$3::jsonb WHERE room_id=$1 AND ticket=$2",id,ticket,Encode(marker));
                    return;
                }
                if(game=="morph")
                {
                    await PrefetchMorph(db,m,profile,ticket,ct);
                    return;
                }
                settings=await ReadSettings(db,m.OwnerId);

                echoSong=game=="music";
                if(echoSong && (!b.EchoSong || !b.MusicConsent)) throw Fault.Denied();
                if(game=="music")
                    choices=await EchoHistory(db,m,b.Player);
            }
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            // A live request can wait for one outstanding editorial call.
            timeout.CancelAfter(TimeSpan.FromMinutes(6));
            var prepared=await Prepare(new Actor(m.OwnerId,"","user",""),m,game,profile,
                Instructions(settings,game,Selection(m.Board!,game)),choices,timeout.Token,echoSong);
            payload=JsonSerializer.Serialize(prepared,Db.Json);
        }
        catch(Exception ex) when(!ct.IsCancellationRequested)
        {
            logger.LogWarning("Preparazione tabellone indisponibile ({Kind}).",ex.GetType().Name);
            payload="null";
        }
        await using var write=await pool.OpenConnectionAsync(ct);
        await write.Exec("UPDATE board_jobs SET payload=$3::jsonb WHERE room_id=$1 AND ticket=$2",id,ticket,payload);
    }

    private static string GameName(string game) => game switch
    {
        "quiz"=>"Domande", "words"=>"Parole vietate", "music"=>"Indovina la canzone",
        "draw"=>"Disegno", "sketch"=>"Indovina cosa disegno", "lips"=>"Lettura delle labbra", "discover"=>"Scova la parola",
        "morph"=>"Morphing", "guillotine"=>"Ghigliottina",
        "songClues"=>"Indovina la canzone dagli indizi", "mime"=>"Mimo", "person"=>"Indovina chi sono", "order"=>"Metti in ordine", _=>game
    };

    // With no fixed number of rounds, validate one card per selected game
    // up front. Subsequent draws still check availability under the room lock.
    private static IEnumerable<string> RequiredSlots(Match m) =>
        m.ScoreTarget>0 && m.Turn==0 ? m.Board!.Options.Weights.Keys : m.Board!.Schedule.Skip(m.Turn);

    private static async Task BeginBoard(NpgsqlConnection db,Match m,RequestInfo info)
    {
        var b=m.Board!;
        var profile=(info.Profile ?? (await ReadDeck(db,m)).Profile).Checked();
        if(info.Sources!=null)
            foreach(var pair in info.Sources) ValidateSource(pair.Key,pair.Value);
        var settings=await ReadSettings(db,m.OwnerId);
        foreach(var game in b.Options.Weights.Keys)
        {
            bool dedicated=game=="music" && info.SongArchive || game=="person" && info.SongClues;
            var selection=info.Sources==null
                ? new GameSource(info.Generate && Dynamic(game) && !dedicated ? "ai":"deck",[])
                : Selection(info,game);
            if(selection.Mode=="deck")
            {
                var fallback=game=="sketch" ? info.SketchFilter?.Difficulty ?? 0 : profile.Difficulty;
                selection=selection with {Difficulty=SourceDifficulty.Archive(selection.Difficulty,fallback)};
            }
            if(selection.Mode=="ai")
            {
                if(dedicated) throw Fault.Invalid("Seleziona una sola fonte per la prova.");
                ApplyGuide(profile,selection);
                Instructions(settings,game,selection);
            }
            b.Sources[game]=selection;
        }
        b.Player=info.PlayerId ?? "";
        b.MusicConsent=info.MusicConsent;
        b.EchoSong=info.EchoSong;
        b.SongClues=info.SongClues;
        b.SongArchive=info.SongArchive;
        if(!b.Options.Weights.ContainsKey("music")) b.Player="";
        if(b.Player.Length>128) throw Fault.Invalid("Controlla l’uscita audio selezionata.");
        if(b.SongClues || b.SongArchive || b.Options.Weights.Keys.Any(game=>UsesSongSheet(b,game)))
            await PickSong(db,m,profile,"",b.Player,b.EchoSong,0,b.MusicConsent);
        if(b.Options.Weights.ContainsKey("music") && !b.SongArchive)
        {
            if(Selection(b,"music").Mode!="ai" || !b.MusicConsent) throw Fault.Invalid("Autorizza la scelta con ChatGPT e la riproduzione su Echo.");
            await EchoHistory(db,m,b.Player);
        }
        var opening=RequiredSlots(m).ToArray();
        var sketches=opening.Count(g=>g=="sketch");
        if(sketches>0)
        {
            b.SketchFilter=info.SketchFilter;
            await PickSketch(db,m,b.SketchFilter,sketches);
        }

        var morphTurns=opening.Count(g=>g=="morph");
        if(morphTurns>0) await ConfigureMorph(db,m,info,profile,morphTurns);
        foreach(var group in opening.Where(g=>g is not ("music" or "morph" or "sketch")).GroupBy(g=>g))
        {
            if(UsesSongSheet(b,group.Key) || Selection(b,group.Key).Mode=="ai") continue;
            if(await DrawCard(db,m,group.Key,profile,Names(b,group.Key),group.Count())==null)
                throw Fault.Invalid(m.ScoreTarget>0 ? $"{GameName(group.Key)} · aggiungi almeno una carta ai mazzi selezionati."
                    : $"{GameName(group.Key)} · servono {group.Count()} carte diverse. Aggiungi carte ai mazzi selezionati o riduci i turni.");
        }
        await SaveDeck(db,m.Id,new(profile,null,[]));
    }

    private static async Task<Match?> BoardTick(NpgsqlConnection db,NpgsqlTransaction tx,Match m,DateTimeOffset now)
    {
        if(m.Board is not {} b || m.Phase is not ("preparing" or "roundEnd" or "countdown")
            || m.CancelVote!=null || !(b.Due<=now)) return null;
        // Keep the music checkpoint intact until the player acknowledges stop.
        if (m.Game=="music" && await db.Scalar("SELECT p.id FROM music_players p JOIN echo_remotes e ON e.id=p.id WHERE p.room_id=$1",m.Id)!=null)
        {
            b.Due=now.AddSeconds(2);
            b.Notice="Attendo lo stop audio. Se Echo è scollegato, fermalo e revoca il telecomando in regia.";
            return m;
        }
        var raw=await db.Scalar("SELECT payload::text FROM board_jobs WHERE room_id=$1 AND slot=$2 AND game=$3",
            m.Id,m.Turn,b.Schedule[m.Turn]);
        if(raw==null)
        {
            await db.Exec("UPDATE rooms SET due=now()+interval '500 milliseconds' WHERE id=$1",m.Id);
            await tx.CommitAsync();
            return null;
        }
        var prepared=JsonSerializer.Deserialize<Preparation>(raw,Db.Json);
        await tx.SaveAsync("launch");
        try
        {
            var profile=(await ReadDeck(db,m)).Profile;
            var game=b.Schedule[m.Turn];
            var source=Selection(b,game);
            // Never play old prefetched catalogue content, even after a rolling upgrade.
            if(source.Mode=="deck" && game!="morph")
                prepared=new(new(profile,UsesSongSheet(b,game) ? SongSource() : ArchiveSource()),null);
            if(prepared==null || source.Mode=="ai" && (prepared.Deck.Result?.SourceName!="chatgpt" || prepared.Card==null))
                throw Fault.Invalid("Preparazione non disponibile.");
            // Older saved countdowns may predate the all-team readiness gate.
            if(m.Phase!="countdown" || !Engine.BoardReady(m))
            {
                Engine.PrepareTurn(m,now);
                return m;
            }
            await RequireReleased(db,m.Id);
            var card=prepared.Card;
            await db.Exec("DELETE FROM portrait_frames WHERE room_id=$1",m.Id);
            if(game=="music" && (!b.EchoSong || !b.MusicConsent)) throw Fault.Denied();
            if(game=="words")
            {
                var needed=b.Schedule.Skip(m.Turn).Count(g=>g=="words");
                card=await DrawCard(db,m,game,profile,Names(b,game),needed) ?? throw Fault.Invalid("Parole esaurite.");
            }
            else if(game=="sketch")
                card=await PickSketch(db,m,b.SketchFilter);
            else if(game=="morph")
                card=await ActivateMorph(db,m,prepared);
            else if(UsesSongSheet(b,game))
                card=await PickSong(db,m,profile,game,b.Player,b.EchoSong,0,b.MusicConsent)
                    ?? throw Fault.Invalid("Nessuna canzone disponibile.");
            else if(game=="music")
                card=await Acquire(db,m,b.Player,0,false,card);
            else if(source.Mode=="deck")
                card=await DrawCard(db,m,game,profile,Names(b,game));
            if(card==null || !Engine.CardAvailable(m,card)) throw Fault.Invalid("Carta non disponibile.");
            await SaveDeck(db,m.Id,new(profile,prepared.Deck.Result,Names(b,game)));
            Engine.Launch(m,card,DateTimeOffset.UtcNow);
            await RecordPlay(db,card);
        }
        catch(Exception ex) when(ex is Fault or InvalidOperationException)
        {
            await tx.RollbackAsync("launch");
            // Discard partially applied engine and audio changes together.
            m=await Load(db,m.Id,true);
            Engine.DeferTurn(m,now);
            var board=m.Board!;
            var failed=board.Schedule[m.Turn];
            board.Notice=GameName(failed)+" · "+(Selection(board,failed).Mode=="ai"
                ? "Generazione non riuscita. Controlla ChatGPT e le istruzioni, poi riprova."
                : failed=="songClues" ? "Controlla le canzoni approvate nei mazzi scelti, poi riprova."
                : failed=="music" || UsesSongSheet(board,failed)
                    ? "Controlla brani disponibili, schede e telecomando Echo, poi riprova."
                    : failed=="morph" ? "Controlla le foto dei personaggi approvati e i filtri, poi riprova."
                    : "Controlla i mazzi selezionati, aggiungi carte disponibili e riprova.");
        }
        return m;
    }
}
