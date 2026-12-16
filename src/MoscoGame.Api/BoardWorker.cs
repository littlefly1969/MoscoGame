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
            ON CONFLICT(room_id) DO UPDATE SET slot=$2,game=$3,ticket=$4,payload=NULL,queued=now()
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
            bool ai;
            await using(var db=await pool.OpenConnectionAsync(ct))
            {
                m=await Load(db,id,false);
                if(m.Board is not {} b || m.Turn>=b.Schedule.Count ||
                    await db.Scalar("SELECT ticket FROM board_jobs WHERE room_id=$1 AND ticket=$2",id,ticket)==null) return;
                game=b.Schedule[m.Turn];
                profile=(await ReadDeck(db,m)).Profile;
                settings=await ReadSettings(db,m.OwnerId);
                ai=b.Generate && (game!="music" || b.MusicConsent);
                if(game=="music" && ai)
                    choices=await Choices(db,m,b.Player,0);
            }
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            var prepared=ai ? await Prepare(new Actor(m.OwnerId,"","user",""),m,game,profile,
                settings.For(game),choices,timeout.Token)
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

    private static async Task BeginBoard(NpgsqlConnection db,Match m,Move move,RequestInfo info)
    {
        var b=m.Board!;
        var profile=(info.Profile ?? (await ReadDeck(db,m)).Profile).Checked();
        b.Generate=info.Generate;
        b.Player=info.PlayerId ?? "";
        b.MusicConsent=info.MusicConsent;
        if(b.Options.Weights.ContainsKey("music"))
        {
            if(b.Generate && !b.MusicConsent) throw Fault.Invalid("Autorizza l’invio dei metadati dei brani a ChatGPT.");
            var tracks=await Choices(db,m,b.Player,0);
            if(tracks.Count<b.Schedule.Count(g=>g=="music"))
                throw Fault.Invalid("Il lettore non ha abbastanza brani per tutti i turni musicali.");
        }
        if(!b.Generate)
            foreach(var group in b.Schedule.Where(g=>g!="music").GroupBy(g=>g))
            {
                var count=await db.Scalar("SELECT count(*)::text FROM starter_cards WHERE game=$1",group.Key);
                if(int.Parse(count!)<group.Count())
                    throw Fault.Invalid($"Carte insufficienti per {group.Key}. Riduci i giri o cambia le frequenze.");
            }
        await SaveDeck(db,m.Id,new(profile,null,[]));
    }

    private static async Task<bool> BoardTick(NpgsqlConnection db,NpgsqlTransaction tx,Match m,DateTimeOffset now)
    {
        if(m.Board is not {} b || m.Phase is not ("preparing" or "roundEnd" or "countdown")
            || m.CancelVote!=null || !(b.Due<=now)) return false;
        var raw=await db.Scalar("SELECT payload::text FROM board_jobs WHERE room_id=$1 AND slot=$2 AND game=$3",
            m.Id,m.Turn,b.Schedule[m.Turn]);
        if(raw==null)
        {
            await db.Exec("UPDATE rooms SET due=now()+interval '500 milliseconds' WHERE id=$1",m.Id);
            await tx.CommitAsync();
            return false;
        }
        var prepared=JsonSerializer.Deserialize<Preparation>(raw,Db.Json);
        var original=JsonSerializer.Serialize(m,Db.Json);
        await tx.SaveAsync("launch");
        try
        {
            var profile=(await ReadDeck(db,m)).Profile;
            var game=b.Schedule[m.Turn];
            if(prepared==null && b.Generate && profile.Fallback)
                prepared=new(new(profile,Backup("Generazione non disponibile.",game),[]),null);
            if(prepared==null) throw Fault.Invalid("Preparazione non disponibile.");
            if(m.Phase!="countdown")
            {
                Engine.PrepareTurn(m,now);
                return true;
            }
            await RequireReleased(db,m.Id);
            var card=prepared.Card;
            if(game=="music")
                card=await Acquire(db,m,b.Player,0,false,card?.Id);
            else if(card==null || !Engine.CardAvailable(m,card))
            {
                if(prepared.Deck.Result?.SourceName=="chatgpt" && !profile.Fallback) throw Fault.Invalid("Carta esaurita.");
                card=await Reserve(db,m,game,profile) ?? throw Fault.Invalid("Mazzo esaurito.");
            }
            await SaveDeck(db,m.Id,prepared.Deck);
            await db.Exec("DELETE FROM portrait_frames WHERE room_id=$1",m.Id);
            m.ExternalWordDeck=game=="words";
            Engine.Launch(m,card,DateTimeOffset.UtcNow);
        }
        catch(Exception ex) when(ex is Fault or InvalidOperationException)
        {
            await tx.RollbackAsync("launch");
            // Discard partially applied engine and audio changes together.
            var clean=JsonSerializer.Deserialize<Match>(original,Db.Json)!;
            m.Board=clean.Board;
            m.MusicPlayer=clean.MusicPlayer;
            m.MusicActivity=clean.MusicActivity;
            m.MusicPosition=clean.MusicPosition;
            m.MusicAnchorTicks=clean.MusicAnchorTicks;
            Engine.DeferTurn(m,now);
        }
        return true;
    }
}
