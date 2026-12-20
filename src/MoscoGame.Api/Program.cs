using Microsoft.AspNetCore.HttpOverrides;
using System.Net;
using MoscoGame.Api;
using Npgsql;
using System.Text.Json;
using System.Threading.RateLimiting;

var webRoot = Path.GetFullPath("../../web/dist");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args=args, WebRootPath=File.Exists(Path.Combine(webRoot,"index.html")) && !File.Exists("wwwroot/index.html") ? webRoot : "wwwroot"
});
var cfg = builder.Configuration;
var postgres = new NpgsqlConnectionStringBuilder(cfg.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("Impostare ConnectionStrings__Postgres."));
if (postgres.Host is not ("127.0.0.1" or "localhost" or "::1") &&
    !((postgres.Host ?? "").StartsWith('/')) && postgres.SslMode != SslMode.VerifyFull)
    throw new InvalidOperationException("PostgreSQL remoto richiede SSL Mode=VerifyFull.");
builder.WebHost.ConfigureKestrel(o =>
{
    o.AddServerHeader = false;
    o.Limits.MaxRequestBodySize = 1024 * 1024;
    o.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddSingleton(_=>NpgsqlDataSource.Create(postgres.ConnectionString));
// Only accept one client address from an explicitly trusted immediate peer.
var proxies = (cfg["MOSCO_KNOWN_PROXIES"] ?? "").Split(',',
    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(IPAddress.Parse).ToArray();
var externalTls = cfg.GetValue("MOSCO_TRUST_PROXY_HTTPS",false);
if (externalTls && proxies.Length == 0)
    throw new InvalidOperationException("Indicare gli IP dei proxy HTTPS attendibili.");
if (proxies.Length > 0)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
        if (externalTls)
        {
            options.ForwardedHeaders |= ForwardedHeaders.XForwardedProto;
            options.RequireHeaderSymmetry = true;
        }
        options.ForwardLimit = 1;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var ip in proxies) options.KnownProxies.Add(ip);
    });
}
builder.Services.AddSingleton<RequestLimits>();
builder.Services.AddSingleton<ServerPlans>();
builder.Services.AddSingleton<ChatLink>();
builder.Services.AddSingleton<Identity>();
builder.Services.AddSingleton<Rooms>();
builder.Services.AddSingleton(_=>new HttpClient(new SocketsHttpHandler
{
    AllowAutoRedirect=false, UseCookies=false, PooledConnectionLifetime=TimeSpan.FromMinutes(5)
}) {Timeout=TimeSpan.FromSeconds(20)});
builder.Services.AddSingleton<Recovery>();
builder.Services.AddHostedService(sp=>sp.GetRequiredService<Recovery>());
builder.Services.AddHostedService<ClockWorker>();
builder.Services.AddHostedService<BoardWorker>();
builder.Services.AddHostedService<PersonWorker>();
builder.Services.AddHostedService<SketchWorker>();
builder.Services.AddSingleton<AmazonCatalog>();
builder.Services.AddSingleton<AlexaRequests>();
builder.Services.AddSingleton<AlexaSkill>();
builder.Services.AddHostedService<PreparedWorker>();
builder.Services.AddSignalR(o=>o.MaximumReceiveMessageSize=4096);
builder.Services.AddRateLimiter(options =>
{
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext,string>(c =>
    {
        var path = c.Request.Path.Value?.TrimEnd('/').ToLowerInvariant();
        var (group, permits) = path switch
        {
            "/api/seat/recover" or "/api/login" or "/api/register" or "/api/tv/pair" or "/api/account/delete" => ("auth",60),
            "/api/alexa/skill" => ("skill",120),
            _ when path!=null && path.StartsWith("/api/echo/") && path.EndsWith("/voice") => ("voice-pair",10),
            "/api/guest" => ("guest",120),
            "/api/enter" => ("enter",180),
            "/api/generate" or "/api/chat/test" => ("generate",120),
            "/api/chat/server/link" or "/api/chat/server/start" or "/api/chat/server/finish" => ("pair",90),
            "/api/device" => ("device",36000),
            "/api/me" or "/api/tv/check" => ("session-poll",1800),
            _ when path!=null && (path.StartsWith("/hub") || path.StartsWith("/api/rooms/") && !HttpMethods.IsDelete(c.Request.Method)
                || path.StartsWith("/api/labs/") || path.StartsWith("/api/player/") ||
                (path is "/api/echo/listen" or "/api/echo/ack" or "/api/echo/identify") || path.StartsWith("/api/chat/poll") ||
                path.StartsWith("/api/chat/result")) => ("realtime",12000),
            _ when path!=null && path.StartsWith("/api/") => ("administration",600),
            _ => ("general",1200)
        };
        return RateLimitPartition.GetFixedWindowLimiter($"{c.Connection.RemoteIpAddress}:{group}",_ =>
            new FixedWindowRateLimiterOptions {PermitLimit=permits,Window=TimeSpan.FromMinutes(1)});
    });
    options.OnRejected = async (ctx,ct) =>
    {
        ctx.HttpContext.Response.StatusCode=429;
        await ctx.HttpContext.Response.WriteAsJsonAsync(new {error="Troppe richieste. Attendi un minuto."},ct);
    };
});

var app = builder.Build();
// Fail at startup if a built-in card is invalid, before opening the first room.
await Db.Initialize(app.Services.GetRequiredService<NpgsqlDataSource>());
if (externalTls)
{
    // One hop only. Reject ambiguous/missing values before interpreting any scheme.
    app.Use(async (ctx,next) =>
    {
        if (!ctx.Request.IsHttps)
        {
            var headers = ctx.Request.Headers;
            var peer = ctx.Connection.RemoteIpAddress;
            if (peer?.IsIPv4MappedToIPv6 == true) peer = peer.MapToIPv4();
            if (peer == null || !proxies.Contains(peer) ||
                headers["X-Forwarded-Proto"].ToString() != "https" ||
                !IPAddress.TryParse(headers["X-Forwarded-For"].ToString(),out _))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
        }
        await next();
    });
}
if (proxies.Length > 0) app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.Use(async (ctx,next) =>
{
    var req = ctx.Request;
    var headers = ctx.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    // Keep normal pages unframeable. Only a lab dashboard hosts same-origin lab screens.
    var path = req.Path.Value ?? "";
    var dashboard = path.StartsWith("/collaudo/",StringComparison.Ordinal) && System.Text.RegularExpressions.Regex.IsMatch(path, "^/collaudo/[0-9a-f]{32}$");
    var screen = path.StartsWith("/collaudo/",StringComparison.Ordinal) && System.Text.RegularExpressions.Regex.IsMatch(path, "^/collaudo/[0-9a-f]{32}/schermo/(regia|[0-9a-f]{32})$");
    headers.XFrameOptions = screen ? "SAMEORIGIN" : "DENY";
    headers.CacheControl = "no-store";
    try
    {
        if (!req.IsHttps) throw Fault.Invalid("È richiesto HTTPS.");
        if (!Uri.TryCreate($"https://{req.Host}",UriKind.Absolute,out var origin) ||
            origin.Authority != req.Host.Value && origin.Host != req.Host.Value)
            throw Fault.Invalid("Host non valido.");
        headers.ContentSecurityPolicy = "default-src 'self'; base-uri 'none'; form-action 'self'; " +
            $"object-src 'none'; frame-src '{(dashboard ? "self" : "none")}'; " +
            $"frame-ancestors '{(screen ? "self" : "none")}'; img-src 'self' data: blob:; " +
            $"connect-src 'self' wss://{origin.Authority}; style-src 'self'";
        if (req.Path.StartsWithSegments("/tv")) headers.ContentSecurityPolicy += "; worker-src 'none'";
        if (req.Path.StartsWithSegments("/api") || req.Path.StartsWithSegments("/hub"))
        {
            if (req.Path.StartsWithSegments("/api") && HttpMethods.IsPost(req.Method) && !req.HasJsonContentType())
                throw new Fault(415,"Invia la richiesta in formato JSON.");
            if (req.Headers.Origin.Count > 0 &&
                !string.Equals(req.Headers.Origin.ToString(),origin.GetLeftPart(UriPartial.Authority),
                    StringComparison.OrdinalIgnoreCase)) throw Fault.Denied();
            if (req.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(req.Method) &&
                !req.Path.Equals("/api/device") &&
                !(HttpMethods.IsPost(req.Method) && req.Path=="/api/alexa/skill") && req.Headers["X-Mosco"] != "1") throw Fault.Denied();
        }
        await next();
    }
    catch (Exception ex) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
    {
        var fault = ex switch
        {
            Fault f => f,
            JsonException or BadHttpRequestException => Fault.Invalid("Richiesta non valida."),
            _ => new Fault(500,"Errore interno. Riprova tra poco.")
        };
        if (fault.Status==500) app.Logger.LogError(ex,"Richiesta non completata {Trace}",ctx.TraceIdentifier);
        ctx.Response.StatusCode=fault.Status;
        if (fault.Report is {} report)
            await ctx.Response.WriteAsJsonAsync(new {error=fault.Message,report});
        else await ctx.Response.WriteAsJsonAsync(new {error=fault.Message});
    }
});
app.UseRateLimiter();
app.UseStatusCodePages(async ctx =>
    await ctx.HttpContext.Response.WriteAsJsonAsync(new {error="Richiesta non valida o risorsa non trovata."}));
app.UseWhen(c=>c.Request.Path.StartsWithSegments("/hub"),branch=>branch.Use(async (c,next)=>
{
    await c.RequestServices.GetRequiredService<Identity>().Authenticate(c,allowTv:true,allowGuest:true);
    await next();
}));
app.UseDefaultFiles();
app.UseStaticFiles();
// Two fixed public paths. Signing material is never mounted into this container.
app.MapMethods("/tv.apk", ["GET", "HEAD"], () =>
    File.Exists("/var/lib/mosco-tv/tv.apk")
        ? Results.File("/var/lib/mosco-tv/tv.apk", "application/vnd.android.package-archive",
            fileDownloadName: "MoscoGame-TV.apk", enableRangeProcessing: true)
        : Results.NotFound());
app.MapGet("/tv.txt", () =>
    File.Exists("/var/lib/mosco-tv/tv.txt")
        ? Results.File("/var/lib/mosco-tv/tv.txt", "text/plain")
        : Results.NotFound());
app.MapGet("/health",()=>Results.Ok(new {status="ok"}));
app.MapHub<GameHub>("/hub");
Rooms.MapEchoPlayback(app);
Rooms.MapPeople(app);
Rooms.MapSketches(app);
Rooms.MapPrepared(app);
EchoRemote.Map(app);
AlexaSkill.Map(app);
ChatLink.Map(app);
Identity.Map(app);
Rooms.Map(app);
app.MapFallback("/api/{**path}",()=>Results.NotFound());
app.MapFallbackToFile("index.html");
app.Run();
