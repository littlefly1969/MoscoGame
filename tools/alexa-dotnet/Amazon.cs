using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MoscoGame.Alexa;

// Unofficial personal-device protocol. No password, MFA seed, login proxy or arbitrary host.
internal sealed class AlexaFailure(string stage, int? status = null) : Exception(stage)
{
    public string Stage { get; } = stage;
    public int? Status { get; } = status;
}
internal static class J
{
    internal static JsonElement Get(this JsonElement j, string key) =>
        j.ValueKind == JsonValueKind.Object && j.TryGetProperty(key, out var value) ? value : default;
    internal static string Str(this JsonElement j, string key) =>
        j.Get(key).ValueKind == JsonValueKind.String ? j.Get(key).GetString()! : "";
    internal static bool True(this JsonElement j, string key) => j.Get(key).ValueKind == JsonValueKind.True;
    internal static IEnumerable<JsonElement> Items(this JsonElement j) =>
        j.ValueKind == JsonValueKind.Array ? j.EnumerateArray().ToArray() : [];
    internal static int Int(this JsonElement j, string key) =>
        j.Get(key).ValueKind == JsonValueKind.Number && j.Get(key).TryGetInt32(out var n) ? n : -1;
    internal static JsonElement Parse(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return default;
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }
}
internal sealed record Credentials(string RefreshToken, string Serial, string AuthDomain, string Marketplace);
internal sealed record Device(string Serial, string Type, string Owner, string Name, bool Group=false);
internal sealed class Enrollment
{
    internal const string AppVersion = "2.2.651540.0";
    internal const string AppName = "Amazon Alexa";
    private readonly string serial = Guid.NewGuid().ToString("N").ToUpperInvariant();
    private readonly string verifier = B64(RandomNumberGenerator.GetBytes(32));
    private readonly DateTimeOffset expires = DateTimeOffset.UtcNow.AddMinutes(10);
    private bool consumed;
    internal string AuthDomain { get; }
    internal string Marketplace { get; }
    private const string DeviceType = "A2IVLV5VM2W81";
    // Encode the whole serial#type once. The suffix used to be hex encoded twice.
    private string DeviceId => Convert.ToHexString(Encoding.ASCII.GetBytes(serial + "#" + DeviceType)).ToLowerInvariant();
    internal Enrollment(string authDomain = "amazon.com", string marketplace = "amazon.it")
    {
        if (authDomain is not ("amazon.com" or "amazon.it") || marketplace != "amazon.it")
            throw new AlexaFailure("dominio non supportato");
        AuthDomain = authDomain; Marketplace = marketplace;
    }
    private static string B64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');
    internal string Url => "https://www." + AuthDomain + "/ap/register?" + Query(new()
    {
        ["openid.return_to"] = "https://www." + AuthDomain + "/ap/maplanding",
        ["openid.assoc_handle"] = "amzn_dp_project_dee_ios" + (AuthDomain == "amazon.it" ? "_it" : ""),
        ["openid.identity"] = "http://specs.openid.net/auth/2.0/identifier_select",
        ["openid.claimed_id"] = "http://specs.openid.net/auth/2.0/identifier_select",
        ["pageId"] = "amzn_dp_project_dee_ios" + (AuthDomain == "amazon.it" ? "_it" : ""),
        ["accountStatusPolicy"] = "P1", ["openid.mode"] = "checkid_setup",
        ["openid.ns.oa2"] = "http://www.amazon.com/ap/ext/oauth/2",
        ["openid.oa2.client_id"] = "device:" + DeviceId,
        ["openid.ns.pape"] = "http://specs.openid.net/extensions/pape/1.0",
        ["openid.oa2.response_type"] = "code", ["openid.ns"] = "http://specs.openid.net/auth/2.0",
        ["openid.pape.max_auth_age"] = "0", ["openid.oa2.scope"] = "device_auth_access offline_access",
        ["openid.oa2.code_challenge_method"] = "S256",
        ["openid.oa2.code_challenge"] = B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
        ["language"] = "it_IT"
    });
    private static string Query(Dictionary<string,string> values) => string.Join("&", values.Select(x =>
        Uri.EscapeDataString(x.Key) + "=" + Uri.EscapeDataString(x.Value)));
    internal string ParseRedirect(string input)
    {
        if (input.Length > 16384 || !Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != "https" || uri.Host != "www." + AuthDomain || !uri.IsDefaultPort
            || uri.UserInfo != "" || uri.AbsolutePath != "/ap/maplanding" || uri.Fragment != "")
            throw new AlexaFailure("indirizzo finale Amazon non valido");
        var codes = uri.Query.TrimStart('?').Split('&').Select(x => x.Split('=', 2))
            .Where(x => x.Length == 2 && Uri.UnescapeDataString(x[0]) == "openid.oa2.authorization_code")
            .Select(x => WebUtility.UrlDecode(x[1])).ToArray();
        if (codes.Length != 1 || string.IsNullOrWhiteSpace(codes[0]) || codes[0].Length > 4096 ||
            codes[0].Any(char.IsControl)) throw new AlexaFailure("codice Amazon assente o non valido");
        return codes[0];
    }
    internal async Task<Credentials> Register(HttpClient http, string redirect, CancellationToken ct)
    {
        if (consumed || DateTimeOffset.UtcNow >= expires) throw new AlexaFailure("associazione scaduta");
        var code = ParseRedirect(redirect);
        consumed = true;
        var frc = Convert.ToBase64String(RandomNumberGenerator.GetBytes(313)).TrimEnd('=');
        var map = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new {
            device_user_dictionary = Array.Empty<object>(), device_registration_data = new {software_version="1"},
            app_identifier = new {app_version=AppVersion, bundle_id="com.amazon.echo"}
        })).TrimEnd('=');
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api." + AuthDomain + "/auth/register");
        request.Headers.TryAddWithoutValidation("Cookie", "frc=" + frc + "; map-md=" + map);
        request.Headers.TryAddWithoutValidation("x-amzn-identity-auth-domain", "api." + AuthDomain);
        request.Content = JsonContent.Create(new {
            requested_extensions = new[] {"device_info", "customer_info"},
            cookies = new {website_cookies=Array.Empty<object>(), domain="." + AuthDomain},
            registration_data = new {domain="Device", app_version=AppVersion, device_type=DeviceType,
                device_name="%FIRST_NAME%'s%DUPE_STRATEGY_1ST%Amazon Alexa", os_version="18.3.1",
                device_serial=serial, device_model="iPhone", app_name=AppName, software_version="1"},
            auth_data = new {client_id=DeviceId, authorization_code=code, code_verifier=verifier,
                code_algorithm="SHA-256", client_domain="DeviceLegacy"},
            user_context_map = new {frc},
            requested_token_type = new[] {"bearer", "mac_dms", "website_cookies"}
        });
        var result = await Amazon.Send(http, request, "registrazione Amazon", ct);
        var token = result.Get("response").Get("success").Get("tokens").Get("bearer").Str("refresh_token");
        if (token.Length == 0) throw new AlexaFailure("registrazione Amazon rifiutata");
        return new(token, serial, AuthDomain, Marketplace);
    }
}
internal sealed class Amazon : IDisposable
{
    private readonly Credentials credentials;
    private readonly HttpClient auth;
    private readonly Func<CookieContainer?,HttpClient> factory;
    private HttpClient? runtime;
    private const string RegionalHost = "https://eu-api-alexa.amazon.it";
    private string? apiHost;
    private DateTimeOffset refreshed;
    private string csrf = "";
    private readonly SemaphoreSlim mutex = new(1,1);
    private string Host => "https://alexa." + credentials.Marketplace;
    internal Amazon(Credentials credentials, Func<CookieContainer?,HttpClient>? factory = null)
    {
        if (credentials.AuthDomain is not ("amazon.com" or "amazon.it") || credentials.Marketplace != "amazon.it"
            || string.IsNullOrEmpty(credentials.RefreshToken)) throw new AlexaFailure("profilo Amazon non valido");
        this.credentials = credentials;
        this.factory = factory ?? NewHttp;
        auth = this.factory(null);
    }
    internal static HttpClient NewHttp(CookieContainer? cookies = null)
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All, UseCookies = cookies != null };
        if (cookies != null) handler.CookieContainer = cookies;
        var client = new HttpClient(handler) {Timeout = TimeSpan.FromSeconds(15)};
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "AmazonWebView/Amazon Alexa/" + Enrollment.AppVersion + "/iOS/18.3.1/iPhone");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language","it-IT");
        return client;
    }
    internal static async Task<JsonElement> Send(HttpClient http, HttpRequestMessage request, string stage, CancellationToken ct)
    {
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            // 404 does not necessarily mean a retired route. Never echo the body or request URI.
            if (response.StatusCode == HttpStatusCode.NotFound && request.RequestUri?.AbsolutePath == "/api/np/command"
                && response.Content.Headers.ContentLength is > 0 and <= 16384)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                if (error.Contains("UnsupportedProvider",StringComparison.OrdinalIgnoreCase))
                    stage += " · sorgente non controllabile (UnsupportedProvider)";
            }
            throw new AlexaFailure(stage, (int)response.StatusCode);
        }
        var body = await response.Content.ReadAsStringAsync(ct);
        try { return J.Parse(body); } catch (JsonException) { throw new AlexaFailure(stage + ": risposta non JSON"); }
    }
    private Dictionary<string,string> TokenForm(string type) => new()
    {
        ["app_name"]=Enrollment.AppName, ["app_version"]=Enrollment.AppVersion,
        ["di.sdk.version"]="6.12.4", ["di.hw.version"]="iPhone", ["di.os.name"]="iOS",
        ["di.os.version"]="18.3.1", ["source_token_type"]="refresh_token",
        ["source_token"]=credentials.RefreshToken, ["requested_token_type"]=type
    };
    // Match the website API advertised for this marketplace. Only literal HTTPS
    // origins are permitted. Never use an arbitrary URL or move cookies to another market.
    private async Task<string> Discover(HttpClient client,string token,CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(3));
        using var request = new HttpRequestMessage(HttpMethod.Get,Host+"/api/endpoints");
        WebsiteHeaders(request,token);
        try
        {
            var info=await Send(client,request,"configurazione Alexa",limit.Token);
            var declared=info.Str("websiteApiUrl");
            if (info.Str("retailDomain") is "" or "amazon.it")
            {
                if (declared==RegionalHost || declared==RegionalHost+"/") return RegionalHost;
                if (declared==Host || declared==Host+"/") return Host;
            }
            Console.Error.WriteLine("Alexa: indirizzo API non riconosciuto, mantengo il sito italiano.");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is AlexaFailure or HttpRequestException or OperationCanceledException)
        {
            Console.Error.WriteLine("Alexa: configurazione regionale non disponibile, mantengo il sito italiano.");
        }
        ct.ThrowIfCancellationRequested();
        return Host;
    }

    private void WebsiteHeaders(HttpRequestMessage req,string token)
    {
        req.Headers.TryAddWithoutValidation("csrf",token);
        req.Headers.TryAddWithoutValidation("Origin",Host);
        req.Headers.Referrer=new Uri(Host+"/spa/index.html");
        req.Headers.Accept.ParseAdd("application/json");
    }

    private async Task Refresh(CancellationToken ct)
    {
        // Exchange directly for the local marketplace; never persist transient cookies.
        var form = TokenForm("auth_cookies"); form["domain"]="." + credentials.Marketplace;
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://www." + credentials.Marketplace + "/ap/exchangetoken/cookies");
        req.Headers.TryAddWithoutValidation("x-amzn-identity-auth-domain", "api." + credentials.Marketplace);
        req.Content = new FormUrlEncodedContent(form);
        var data = await Send(auth, req, "rinnovo cookie Amazon", ct);
        var freshJar = new CookieContainer();
        var domain = "." + credentials.Marketplace;
        var root = new Uri(Host);
        foreach (var item in data.Get("response").Get("tokens").Get("cookies").Get(domain).Items())
        {
            var name = item.Str("Name"); var value = item.Str("Value").Trim('"');
            if (Regex.IsMatch(name, @"^(session-id|session-id-time|session-token|ubid-.+|lc-.+|x-.+|at-.+|sess-at-.+|frc|map-md|csrf)$")
                && !value.Any(char.IsControl))
                try { freshJar.Add(root,new Cookie(name,value,"/"){Secure=true}); } catch (CookieException) { }
        }
        if (freshJar.Count == 0) throw new AlexaFailure("cookie Amazon mancanti");
        using var provisional = factory(freshJar);
        var freshCsrf = freshJar.GetCookies(root)["csrf"]?.Value ?? "";
        foreach (var path in new[]{"/api/language","/spa/index.html","/api/devices-v2/device?cached=false","/api/strings"})
        {
            if (freshCsrf.Length > 0) break;
            using var response = await provisional.GetAsync(Host + path, ct);
            freshCsrf = freshJar.GetCookies(root)["csrf"]?.Value ?? "";
        }
        if (freshCsrf.Length == 0) throw new AlexaFailure("CSRF Amazon mancante");
        var selected=await Discover(provisional,freshCsrf,ct);
        freshCsrf=freshJar.GetCookies(root)["csrf"]?.Value ?? freshCsrf;
        var target=new Uri(selected);
        // Keep only the selected host's operational cookies. The refresh token stays with auth.
        var operational=new CookieContainer();
        foreach (Cookie cookie in freshJar.GetCookies(root))
            if (Regex.IsMatch(cookie.Name,@"^(session-id|session-id-time|session-token|ubid-.+|x-.+|at-.+|sess-at-.+|csrf|frc|map-md)$"))
                operational.Add(target,new Cookie(cookie.Name,cookie.Value,"/"){Secure=true});
        var next=factory(operational);
        runtime?.Dispose();
        apiHost=selected; csrf=freshCsrf; runtime=next; refreshed=DateTimeOffset.UtcNow;
        Console.WriteLine("Sessione Amazon pronta. API Alexa: "+target.Host);
    }
    internal async Task<JsonElement> Request(string path, CancellationToken ct, object? body = null, bool providers = false)
    {
        await mutex.WaitAsync(ct);
        try
        {
            if (runtime == null || DateTimeOffset.UtcNow - refreshed >= TimeSpan.FromHours(12))
                await Refresh(ct);
            using var req = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, apiHost + path);
            WebsiteHeaders(req,csrf);
            if (providers) req.Headers.TryAddWithoutValidation("Routines-Version","3.0.264101");
            if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body),Encoding.UTF8,"application/json");
            var stage=req.RequestUri!.AbsolutePath switch
            {
                "/api/devices-v2/device" => "elenco dispositivi Alexa",
                "/api/np/player" => "stato lettore Alexa",
                "/api/np/command" => "comando lettore Alexa",
                "/api/behaviors/entities" => "servizi musicali Alexa",
                "/api/behaviors/operation/validate" => "validazione brano Alexa",
                "/api/behaviors/preview" => "avvio operazione Alexa",
                _ => "operazione Alexa"
            };
            try { return await Send(runtime!,req,stage,ct); }
            catch (AlexaFailure e) when (e.Status is 401 or 403)
            {
                refreshed = DateTimeOffset.MinValue;
                // Do not retry mutations: delivery may be uncertain.
                throw;
            }
        }
        finally { mutex.Release(); }
    }
    internal static Device[] AudioDevices(JsonElement result)
    {
        var devices=new List<Device>();
        foreach(var d in result.Get("devices").Items())
        {
            if (!d.True("online")) continue;
            var family=d.Str("deviceFamily");
            var group=family=="WHA" || d.Get("clusterMembers").Items().Any();
            if (!group && family is not ("ECHO" or "KNIGHT" or "ROOK" or "ALEXA_VOICE_ENABLED")) continue;
            var device=new Device(d.Str("serialNumber"),d.Str("deviceType"),d.Str("deviceOwnerCustomerId"),
                d.Str("accountName"),group);
            if(device.Serial.Length>0 && device.Type.Length>0 && device.Owner.Length>0 && device.Name.Length>0)
                devices.Add(device);
        }
        // Never pick an ambiguous serial or silently switch to another member of a group.
        return devices.GroupBy(d=>d.Serial).Where(g=>g.Count()==1).Select(g=>g.Single()).ToArray();
    }
    internal async Task<Device[]> Devices(CancellationToken ct) =>
        AudioDevices(await Request("/api/devices-v2/device?cached=false",ct));

    private static string DeviceQuery(Device d) => "deviceSerialNumber=" + Uri.EscapeDataString(d.Serial) + "&deviceType=" + Uri.EscapeDataString(d.Type);
    internal Task<JsonElement> Player(Device d, CancellationToken ct) => Request("/api/np/player?" + DeviceQuery(d) + "&screenWidth=1392&_=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),ct);
    internal Task<JsonElement> Command(Device d, string command, CancellationToken ct)
    {
        var type = command switch { "play"=>"PlayCommand","pause"=>"PauseCommand",
            "next"=>"NextCommand","previous"=>"PreviousCommand",_=>throw new AlexaFailure("comando non consentito") };
        return Request("/api/np/command?" + DeviceQuery(d),ct,new {contentFocusClientId=(string?)null,type});
    }
    // Experimental Italian launch. Never forward a user-supplied phrase to Alexa.
    internal async Task LaunchGame(Device d,CancellationToken ct)
    {
        if(d.Group) throw new AlexaFailure("la Skill richiede un Echo singolo");
        var node=new Dictionary<string,object> {
            ["@type"]="com.amazon.alexa.behaviors.model.OpaquePayloadOperationNode",
            ["type"]="Alexa.TextCommand",["skillId"]="amzn1.ask.1p.tellalexa",
            ["operationPayload"]=new {deviceType=d.Type,deviceSerialNumber=d.Serial,locale="it-IT",
                customerId=d.Owner,text="apri mosco gioco"}
        };
        await Preview(node,ct);
    }

    internal async Task Play(Device d, Song song, CancellationToken ct)
    {
        const string services="/api/behaviors/entities?skillId=amzn1.ask.1p.music";
        JsonElement providers;
        try { providers=await Request(services,ct,providers:true); }
        catch(Exception ex) when(!ct.IsCancellationRequested && ex is
            (HttpRequestException or AlexaFailure {Status:401 or 403 or 408 or >=500 and <=599}))
        {
            // This read is safe to retry, including after an expired session.
            await Task.Delay(150,ct);
            providers=await Request(services,ct,providers:true);
        }
        var items = providers.ValueKind == JsonValueKind.Array ? providers.Items() : providers.Get("entities").Items();
        var id = items.FirstOrDefault(p=>Regex.IsMatch(p.Str("displayName"),@"^amazon\s*music(\s+unlimited)?$",RegexOptions.IgnoreCase)
            && p.Str("availability")=="AVAILABLE").Str("id");
        if (id.Length==0) throw new AlexaFailure("Amazon Music non disponibile");
        const string type = "Alexa.Music.PlaySearchPhrase";
        var payload = JsonSerializer.Serialize(new {deviceType=d.Type,deviceSerialNumber=d.Serial,
            locale="it-IT",customerId=d.Owner,musicProviderId=id,searchPhrase=song.Title+" "+song.Artist});
        var result = await Request("/api/behaviors/operation/validate",ct,new {type,operationPayload=payload});
        var operation = result.Get("operationPayload");
        if (result.Str("result")!="VALID" || operation.ValueKind is not (JsonValueKind.String or JsonValueKind.Object))
            throw new AlexaFailure("ricerca musicale non validata");
        var node = new Dictionary<string,object> {["@type"]="com.amazon.alexa.behaviors.model.OpaquePayloadOperationNode",
            ["type"]=type,["operationPayload"]=operation};
        try { await Preview(node,ct); }
        catch(Exception e) when(e is OperationCanceledException or HttpRequestException or
            AlexaFailure {Status:408 or >=500 and <=599})
        {
            // Delivery can succeed even when the response is lost. The caller
            // still requires positive proof on this speaker before starting.
            Console.Error.WriteLine("Invio ad Alexa incerto. Verifico lo stato senza ripetere la ricerca.");
        }
    }
    private async Task Preview(Dictionary<string,object> node,CancellationToken ct)
    {
        var sequence = new Dictionary<string,object> {["@type"]="com.amazon.alexa.behaviors.model.Sequence",["startNode"]=node};
        await Request("/api/behaviors/preview",ct,new {behaviorId="PREVIEW",sequenceJson=JsonSerializer.Serialize(sequence),status="ENABLED"});
    }
    public void Dispose() { runtime?.Dispose(); auth.Dispose(); mutex.Dispose(); }
}
