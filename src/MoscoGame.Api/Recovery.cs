using MoscoGame.Core;
using Npgsql;

namespace MoscoGame.Api;

// One active Kestrel process per deployment. PostgreSQL owns the session-level lock.
// A second process may not reinterpret a live match as a crashed match on startup.
public sealed class Recovery(NpgsqlDataSource pool, Rooms rooms, ILogger<Recovery> logger) : IHostedService, IAsyncDisposable
{
    private NpgsqlConnection? lease;
    public async Task StartAsync(CancellationToken ct)
    {
        lease = await pool.OpenConnectionAsync(ct);
        if (await lease.Scalar("SELECT 'locked' WHERE pg_try_advisory_lock(46732492)") == null)
            throw new InvalidOperationException("Esiste già un server MoscoGame attivo su questo database.");
        var ids = await lease.Rows("""
            SELECT id FROM rooms WHERE state->>'phase'
            IN ('musicStart','musicPause','musicResume','playing','answering','feedback','verdict','ready','paused','pauseVote','countdown')
            """, r=>r.GetString(0));
        foreach (var id in ids) await rooms.Recover(id);
        await Heartbeat();
    }

    internal async Task Heartbeat()
    {
        try { await WriteClock(); }
        catch (NpgsqlException ex) when (ex.IsTransient && lease?.State == System.Data.ConnectionState.Open)
        {
            // Retry once on the very same session. A new session would lack the exclusive lock.
            logger.LogWarning(ex,"Errore temporaneo del clock. Nuovo tentativo sulla sessione esclusiva.");
            await Task.Delay(150);
            await WriteClock();
        }
    }

    private Task WriteClock() => lease!.Exec("""
        INSERT INTO service_clock VALUES(1,clock_timestamp())
        ON CONFLICT(id) DO UPDATE SET last_seen=EXCLUDED.last_seen
        """);

    public async Task StopAsync(CancellationToken ct)
    {
        if (lease?.State == System.Data.ConnectionState.Open) await Heartbeat();
    }

    public async ValueTask DisposeAsync()
    {
        if (lease != null) await lease.DisposeAsync();
    }
}

public sealed partial class Rooms
{
    internal async Task Recover(string id)
    {
        await using var db = await pool.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        var m = await Load(db,id,true);
        var stopped = (await db.Rows("""
            SELECT greatest(updated,(SELECT last_seen FROM service_clock WHERE id=1))
            FROM rooms WHERE id=$1
            """,r=>r.GetFieldValue<DateTimeOffset>(0),id)).Single();
        if(m.Phase=="countdown" && m.Board!=null)
        {
            // Give reconnected players a full countdown, never reveal a card
            // merely because the service was offline at the scheduled start.
            m.Board.Due=DateTimeOffset.UtcNow.AddSeconds(m.Board.Options.Countdown);
        }
        else if (m.Game == "music")
            Engine.HoldMusic(m,m.Window,stopped);
        else if (!Engine.Tick(m,stopped) || m.Phase is "playing" or "feedback")
            Engine.Apply(m,m.OwnerId,"Sistema",new Move { Type="suspend" },stopped);
        if(m.Board!=null && m.Phase=="suspended") m.Board.TechnicalStop=true;
        await Commit(db,tx,m,"system","technical-stop",Identity.Id());
    }
}
