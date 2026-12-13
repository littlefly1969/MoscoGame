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
            var actor = await identity.Authenticate(Context.GetHttpContext()!,true);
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

public sealed class ClockWorker(NpgsqlDataSource pool, Rooms rooms, Recovery recovery, ILogger<ClockWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        var cleanup = DateTimeOffset.MinValue;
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
                        await db.Exec("""
                            DELETE FROM sessions WHERE expires<=now();
                            DELETE FROM pairing WHERE expires<=now();
                            DELETE FROM devices WHERE expires<=now();
                            """);
                        cleanup = DateTimeOffset.UtcNow.AddMinutes(2);
                    }
                    ids = await db.Rows("SELECT id FROM rooms WHERE due<=now() ORDER BY due LIMIT 100",
                        r=>r.GetString(0));
                }
                foreach (var id in ids) await rooms.Tick(id);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex,"Verifica scadenze interrotta. Nuovo tentativo fra due secondi.");
                await Task.Delay(2000,stoppingToken);
            }
        }
    }
}
