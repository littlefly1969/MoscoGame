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
    private static bool UsesZoomPhotos(BoardState board,string game) => board.ZoomPhotos && game=="zoom";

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
            bool ai,echoSong;
            await using(var db=await pool.OpenConnectionAsync(ct))
            {
                m=await Load(db,id,false);
                if(m.Board is not {} b || m.Turn>=b.Schedule.Count ||
                    await db.Scalar("SELECT ticket FROM board_jobs WHERE room_id=$1 AND ticket=$2",id,ticket)==null) return;
                game=b.Schedule[m.Turn];
                profile=(await ReadDeck(db,m)).Profile;
                if(game is "sketch" or "words" || UsesSongSheet(b,game) || UsesZoomPhotos(b,game))
                {
                    // Selection is inexpensive. Keep only a source marker while waiting for the teams.
                    var marker=new Preparation(new(profile,game=="sketch" ? SketchSource() : null,[]),null);
                    await db.Exec("UPDATE board_jobs SET payload=$3::jsonb WHERE room_id=$1 AND ticket=$2",id,ticket,Encode(marker));
                    return;
                }
                if(game=="morph")
                {
                    await PrefetchMorph(db,m,profile,ticket,ct);
                    return;
                }
                settings=await ReadSettings(db,m.OwnerId);
                ai=b.Generate && (game!="music" || b.MusicConsent);
                echoSong=game=="music" && b.EchoSong;
                if(game=="music" && ai)
                    choices=await Choices(db,m,b.Player,0,echoSong);
            }
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            var prepared=ai ? await Prepare(new Actor(m.OwnerId,"","user",""),m,game,profile,
                settings.For(game),choices,timeout.Token,echoSong)
                : new Preparation(new(profile,new("catalog","Catalogo automatico.","",false),[]),null);
            // Select a reserve now, then revalidate against all intervening
            // draws (especially multi-card word rounds) at the actual start.
            if(game!="music" && prepared.Card==null)
            {
                await using var db=await pool.OpenConnectionAsync(ct);
                Card? card=game=="person" && ai ? await ReservePerson(db,m,m.OwnerId,profile) : null;
                card??=await Reserve(db,m,game,profile);
                prepared=prepared with {Card=card};
            }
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
        "morph"=>"Morphing", "guillotine"=>"Ghigliottina", "zoom"=>"Zoom misterioso",
        "mime"=>"Mimo", "person"=>"Indovina chi sono", "order"=>"Metti in ordine", _=>game
    };

    private static async Task BeginBoard(NpgsqlConnection db,Match m,RequestInfo info)
    {
        var b=m.Board!;
        var profile=(info.Profile ?? (await ReadDeck(db,m)).Profile).Checked();
        b.Generate=info.Generate;
        b.Player=info.PlayerId ?? "";
        b.MusicConsent=info.MusicConsent;
        b.EchoSong=info.EchoSong;
        b.SongClues=info.SongClues;
        b.SongArchive=info.SongArchive;
        if(!b.Options.Weights.ContainsKey("music")) b.Player="";
        if(b.Player.Length>128) throw Fault.Invalid("Seleziona un lettore valido.");
        if(b.SongClues || b.SongArchive)
            await PickSong(db,m,profile,"",b.Player,b.EchoSong,0,b.MusicConsent);
        if(b.Options.Weights.ContainsKey("music") && !b.SongArchive)
        {
            if(b.Generate && !b.MusicConsent) throw Fault.Invalid("Autorizza l’invio dei metadati dei brani a ChatGPT.");
            var tracks=await Choices(db,m,b.Player,0,b.EchoSong);
            if(!b.EchoSong && tracks.Count<b.Schedule.Count(g=>g=="music"))
                throw Fault.Invalid("Il lettore non ha abbastanza brani per tutti i turni musicali.");
        }
        var words=b.Schedule.Count(g=>g=="words");
        if(words>0 && await LocalWord(db,m,profile,words)==null)
            throw Fault.Invalid($"Servono almeno {words} parole diverse tra archivio e catalogo. Approva altre carte o riduci i giri.");
        var sketches=b.Schedule.Count(g=>g=="sketch");
        if(sketches>0)
        {
            b.SketchFilter=info.SketchFilter;
            await PickSketch(db,m,b.SketchFilter,sketches);
        }
        b.ZoomPhotos=info.ZoomPhotos;
        var zoomTurns=b.Schedule.Count(g=>UsesZoomPhotos(b,g));
        if(zoomTurns>0)
        {
            var available=(await ImportedImages(db,m,"zoom")).Count;
            if(available<zoomTurns) throw Fault.Invalid(
                $"Zoom richiede {zoomTurns} soggetti diversi. Ne hai {available} disponibili. Salva altre foto o riduci i turni.");
        }
        var morphTurns=b.Schedule.Count(g=>g=="morph");
        if(morphTurns>0) await ConfigureMorph(db,m,info,profile,morphTurns);
        if(!b.Generate)
            foreach(var group in b.Schedule.Where(g=>g is not ("music" or "morph" or "sketch" or "words")).GroupBy(g=>g))
            {
                if(UsesSongSheet(b,group.Key) || UsesZoomPhotos(b,group.Key)) continue;
                var count=await db.Scalar("SELECT count(*)::text FROM starter_cards WHERE game=$1",group.Key);
                if(int.Parse(count!)<group.Count())
                    throw Fault.Invalid($"Carte insufficienti per {GameName(group.Key)}. Riduci i giri o cambia le frequenze.");
            }
        await SaveDeck(db,m.Id,new(profile,null,[]));
    }

    private static async Task<Match?> BoardTick(NpgsqlConnection db,NpgsqlTransaction tx,Match m,DateTimeOffset now)
    {
        if(m.Board is not {} b || m.Phase is not ("preparing" or "roundEnd" or "countdown")
            || m.CancelVote!=null || !(b.Due<=now)) return null;
        // Keep the music checkpoint intact until the player acknowledges stop.
        if (m.Game=="music" && await db.Scalar("SELECT id FROM music_players WHERE room_id=$1",m.Id)!=null)
        {
            b.Due=now.AddSeconds(2);
            b.Notice="Attendo lo stop audio. Se il lettore è scollegato, fermalo e revocalo in regia.";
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
            // Ignore any legacy AI payload left by a previous version.
            if(UsesSongSheet(b,game)) prepared=new(new(profile,SongSource(),[]),null);
            else if(UsesZoomPhotos(b,game)) prepared=new(new(profile,new("archive","Zoom dall’archivio personale.","",false),[]),null);
            else if(game=="words") prepared=new(new(profile,null,[]),null);
            else if(game is not ("morph" or "sketch") && prepared==null && b.Generate && profile.Fallback)
                prepared=new(new(profile,Backup("Generazione non disponibile.",game),[]),null);
            if(prepared==null) throw Fault.Invalid("Preparazione non disponibile.");
            // Older saved countdowns may predate the all-team readiness gate.
            if(m.Phase!="countdown" || !Engine.BoardReady(m))
            {
                Engine.PrepareTurn(m,now);
                return m;
            }
            await RequireReleased(db,m.Id);
            var card=prepared.Card;
            await db.Exec("DELETE FROM portrait_frames WHERE room_id=$1",m.Id);
            if(game=="words")
            {
                var needed=b.Schedule.Skip(m.Turn).Count(g=>g=="words");
                prepared=await LocalWord(db,m,profile,needed) ?? throw Fault.Invalid("Parole esaurite.");
                card=prepared.Card!;
            }
            else if(game=="sketch")
                card=await PickSketch(db,m,b.SketchFilter);
            else if(UsesZoomPhotos(b,game))
            {
                var candidates=await ImportedImages(db,m,"zoom");
                if(candidates.Count==0) throw Fault.Invalid("Foto Zoom esaurite.");
                card=await LoadImportedImage(db,m,candidates[Random.Shared.Next(candidates.Count)]);
            }
            else if(game=="morph")
                card=await ActivateMorph(db,m,prepared);
            else if(UsesSongSheet(b,game))
                card=await PickSong(db,m,profile,game,b.Player,b.EchoSong,0,b.MusicConsent)
                    ?? throw Fault.Invalid("Nessuna canzone disponibile.");
            else if(game=="music")
                card=await Acquire(db,m,b.Player,0,false,card,b.EchoSong);
            else if(card==null || !Engine.CardAvailable(m,card))
            {
                if(prepared.Deck.Result?.SourceName=="chatgpt" && !profile.Fallback) throw Fault.Invalid("Carta esaurita.");
                card=await Reserve(db,m,game,profile) ?? throw Fault.Invalid("Mazzo esaurito.");
                if (prepared.Deck.Result is {SourceName:"chatgpt"} original)
                    prepared=prepared with { Deck=prepared.Deck with {
                        Result=Backup("Carta ChatGPT già usata durante la preparazione.",game,original.Report),
                        Remaining=[] } };
            }
            await SaveDeck(db,m.Id,prepared.Deck);
            m.ExternalWordDeck=game=="words";
            Engine.Launch(m,card,DateTimeOffset.UtcNow);
        }
        catch(Exception ex) when(ex is Fault or InvalidOperationException)
        {
            await tx.RollbackAsync("launch");
            // Discard partially applied engine and audio changes together.
            m=await Load(db,m.Id,true);
            var sketch=m.Board!.Schedule[m.Turn]=="sketch";
            var morph=m.Board!.Schedule[m.Turn]=="morph";
            Engine.DeferTurn(m,now);
            if(UsesSongSheet(m.Board,m.Board.Schedule[m.Turn]) && m.Phase=="boardBlocked")
                m.Board.Notice="Canzoni non disponibili. Verifica le schede approvate e, per l’ascolto, il lettore e la verifica Amazon.";
            if(sketch && m.Phase=="boardBlocked")
                m.Board.Notice="Disegni esauriti per i filtri scelti. Approva altre carte e riprova.";
            if(UsesZoomPhotos(m.Board,m.Board.Schedule[m.Turn]) && m.Phase=="boardBlocked")
                m.Board.Notice="Foto Zoom esaurite. Salva un nuovo soggetto nell’archivio personale e riprova.";
            if(m.Board.Schedule[m.Turn]=="words" && m.Phase=="boardBlocked")
                m.Board.Notice="Parole esaurite. Approva altre carte in archivio e riprova.";
            if(morph && m.Phase=="boardBlocked")
                m.Board.Notice="Morphing non disponibile. Controlla la maschera e i volti attivi o le sequenze importate, poi riprova.";
        }
        return m;
    }
}
