using System.Threading.RateLimiting;

namespace MoscoGame.Api;

// IP ceilings are applied first. Only verified credentials can allocate a bucket.
public sealed class RequestLimits : IDisposable
{
    private readonly PartitionedRateLimiter<(string Key,int Limit)> limiter =
        PartitionedRateLimiter.Create<(string Key,int Limit),string>(item =>
            RateLimitPartition.GetFixedWindowLimiter(item.Key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit=item.Limit, Window=TimeSpan.FromMinutes(1), QueueLimit=0
            }));

    private void Check(string key, int limit)
    {
        using var lease = limiter.AttemptAcquire((key,limit));
        if (!lease.IsAcquired) throw new Fault(429,"Troppe richieste. Attendi un minuto.");
    }

    public static void Device(HttpContext ctx, string digest) =>
        ctx.RequestServices.GetRequiredService<RequestLimits>().Check("device:"+digest,7200);

    public static void Session(HttpContext ctx, string digest)
    {
        var limits = ctx.RequestServices.GetRequiredService<RequestLimits>();
        var (group,max) = ctx.Request.Path.Value?.TrimEnd('/').ToLowerInvariant() switch
        {
            "/api/generate" or "/api/chat/test" => ("generate",12),
            "/api/zoom/photos/search" or "/api/zoom/photos/select" => ("zoom-photo",12),
            "/api/enter" => ("enter",60),
            "/api/account/delete" => ("delete-account",5),
            "/api/me" => ("session-poll",240),
            "/api/labs" => ("create-lab",30),
            _ when ctx.Request.Path.StartsWithSegments("/api/labs") => ("lab",9000),
            _ when (ctx.Request.Path.StartsWithSegments("/api/rooms") && !HttpMethods.IsDelete(ctx.Request.Method)) ||
                ctx.Request.Path.StartsWithSegments("/hub") => ("game",3000),
            _ => ("administration",300)
        };
        limits.Check(group+":"+digest,max);
    }

    public void Dispose() => limiter.Dispose();
}
