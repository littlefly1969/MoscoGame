using Microsoft.AspNetCore.SignalR;
using Npgsql;

namespace MoscoGame.Api;

public sealed class GameHub(Identity identity, NpgsqlDataSource pool) : Hub
{
    // Only revision invalidations go through the hub. Each actual view is freshly authorized.
    public async Task Watch(string id)
    {
        try
        {
            var actor = await identity.Authenticate(Context.GetHttpContext()!,allowTv:true,allowGuest:true);
            await using var db = await pool.OpenConnectionAsync();
            await Identity.Access(db,actor,id);
            if (Context.Items["room"] is string old && old != id)
                await Groups.RemoveFromGroupAsync(Context.ConnectionId,old);
            await Groups.AddToGroupAsync(Context.ConnectionId,id);
            Context.Items["room"] = id;
        }
        catch (Fault) { throw new HubException("Accesso negato."); }
    }
}

public sealed class ClockWorker(NpgsqlDataSource pool, Rooms rooms, Recovery recovery, ILogger<ClockWorker> logger,
    IConfiguration config) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        var cleanup = DateTimeOffset.MinValue;
        var retention = Math.Clamp(config.GetValue("MOSCO_FINISHED_DAYS",0),0,36500);
        var history = DateTimeOffset.MinValue;
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            // Loss of the exclusive database session must stop this process.
            await recovery.Heartbeat();
            try
            {
                List<string> ids;
                await using (var db = await pool.OpenConnectionAsync(stoppingToken))
                {
                    if (cleanup < DateTimeOffset.UtcNow)
                    {
                        var expired = await db.Rows("""
                            SELECT digest FROM sessions WHERE guest_id IS NOT NULL AND expires<=now() LIMIT 200
                            """,r=>r.GetString(0));
                        foreach (var digest in expired)
                            await rooms.SignOut(db,digest);
                        await db.Exec("""
                            DELETE FROM seat_codes WHERE expires<=now();
                            DELETE FROM registration_invites WHERE expires<=now();
                            DELETE FROM sessions WHERE guest_id IS NULL AND expires<=now();
                            DELETE FROM pairing WHERE expires<=now();
                            DELETE FROM devices WHERE expires<=now();
                            """);
                        cleanup = DateTimeOffset.UtcNow.AddMinutes(2);
                    }
                    if (history < DateTimeOffset.UtcNow)
                    {
                        // Never prune idempotency records for a live or suspended game.
                        await db.Exec("""
                            DELETE FROM generation_usage WHERE day < (now() AT TIME ZONE 'UTC')::date - 90;
                            DELETE FROM commands c USING rooms r WHERE r.id=c.room_id
                                AND r.state->>'phase'='finished' AND r.updated < now()-interval '30 days';
                            """);
                        if (retention > 0)
                            await db.Exec("""
                                DELETE FROM rooms WHERE state->>'phase'='finished'
                                    AND updated < now()-make_interval(days => $1)
                                    AND NOT EXISTS (SELECT 1 FROM music_players p JOIN echo_remotes e ON e.id=p.id WHERE p.room_id=rooms.id)
                                """,retention);
                        history = DateTimeOffset.UtcNow.AddHours(6);
                    }
                    ids = await db.Rows("SELECT id FROM rooms WHERE due<=now() ORDER BY due LIMIT 500",
                        r=>r.GetString(0));
                }
                foreach (var id in ids)
                {
                    try { await rooms.Tick(id); }
                    catch (Fault f) when (f.Status==403) { /* Room deleted after the due query. */ }
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex,"Verifica scadenze interrotta. Nuovo tentativo fra due secondi.");
                await Task.Delay(2000,stoppingToken);
            }
        }
    }
}
