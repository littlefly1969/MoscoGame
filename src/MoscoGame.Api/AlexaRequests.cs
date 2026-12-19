using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MoscoGame.Api;

// No Amazon credentials or browser session are accepted as proof of a Skill request.
internal sealed class AlexaRequests(HttpClient http, IConfiguration config)
{
    private string SkillId { get; } = config["MOSCO_ALEXA_SKILL_ID"]?.Trim() ?? "";
    internal bool Enabled => ValidId(SkillId);
    internal static bool ValidId(string? id) => Regex.IsMatch(id?.Trim()??"",@"\Aamzn1\.ask\.skill\.[a-zA-Z0-9-]{1,128}\z");
    private readonly Lock gate = new();
    private readonly Dictionary<string,DateTimeOffset> seen = [];
    private readonly SemaphoreSlim fetching = new(1,1);
    private sealed record Cached(Uri Url, string Pem, DateTime Until);
    private Cached? cache;

    internal static Uri? CertificateUrl(string raw)
    {
        if (raw.Length>512 || raw.Contains('\\') || raw.Any(char.IsWhiteSpace) ||
            !Uri.TryCreate(raw,UriKind.Absolute,out var url) || url.Scheme!="https" ||
            url.Host!="s3.amazonaws.com" || url.Port!=443 || url.UserInfo!="" ||
            url.Query!="" || url.Fragment!="" ||
            !Regex.IsMatch(url.AbsolutePath,@"\A/echo\.api/[A-Za-z0-9_./-]+\.pem\z")) return null;
        return url;
    }

    private async Task<string?> Fetch(Uri url,CancellationToken ct)
    {
        if(!await fetching.WaitAsync(750,ct)) return null;
        try
        {
            if(cache is {} item && item.Url==url && item.Until>DateTime.UtcNow) return item.Pem;
            // Program registers a no-redirect client. Bound time, fetch rate and response size.
            if(Environment.TickCount64<nextFetch) return null;
            nextFetch=Environment.TickCount64+1000;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(3500);
            using var res=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            if(!res.IsSuccessStatusCode) return null;
            await res.Content.LoadIntoBufferAsync(65536,timeout.Token);
            var pem=await res.Content.ReadAsStringAsync(timeout.Token);
            using var chain=new X509Chain();
            chain.ChainPolicy.DisableCertificateDownloads=true;
            chain.ChainPolicy.RevocationMode=X509RevocationMode.NoCheck;
            if(!Trusted(pem,chain)) return null;
            var expiry=chain.ChainElements.Cast<X509ChainElement>().Min(x=>x.Certificate.NotAfter.ToUniversalTime());
            var limit=DateTime.UtcNow.AddMinutes(15);
            cache=new(url,pem,expiry<limit?expiry:limit);
            return pem;
        }
        finally {fetching.Release();}
    }
    private long nextFetch;

    internal static bool Trusted(string pem,X509Chain chain)
    {
        var certs=new X509Certificate2Collection();
        certs.ImportFromPem(pem);
        try
        {
            if(certs.Count==0 || !certs[0].MatchesHostname("echo-api.amazon.com",allowWildcards:false,allowCommonName:false))
                return false;
            for(var i=1;i<certs.Count;i++) chain.ChainPolicy.ExtraStore.Add(certs[i]);
            return chain.Build(certs[0]);
        }
        finally { foreach(var cert in certs) cert.Dispose(); }
    }

    internal static bool Signed(string pem, byte[] raw, byte[] signature)
    {
        using var cert=X509Certificate2.CreateFromPem(pem);
        using var rsa=cert.GetRSAPublicKey();
        return rsa!=null && rsa.VerifyData(raw,signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
    }

    internal async Task<Utterance?> Verify(HttpRequest req)
    {
        if(!Enabled || req.ContentLength>65536 ||
            CertificateUrl(req.Headers["SignatureCertChainUrl"].ToString()) is not {} url) return null;
        try
        {
            var signature=Convert.FromBase64String(req.Headers["Signature-256"].ToString());
            if(signature.Length is <128 or >1024) return null;
            var ct=req.HttpContext.RequestAborted;
            var buffer=new byte[65537];
            var count=await req.Body.ReadAtLeastAsync(buffer,buffer.Length,false,ct);
            if(count is 0 or >65536) return null;
            var raw=buffer[..count];
            var pem=await Fetch(url,ct);
            if(pem==null || !Signed(pem,raw,signature)) return null;
            using var doc=JsonDocument.Parse(raw);
            return Parse(doc.RootElement,DateTimeOffset.UtcNow);
        }
        catch(Exception ex) when(ex is HttpRequestException or CryptographicException or JsonException
            or FormatException or ArgumentException or IOException or OperationCanceledException) { return null; }
    }

    internal sealed record Utterance(string Device,string Session,string Type,string Intent,string Answer,DateTimeOffset At);
    internal Utterance? Parse(JsonElement body,DateTimeOffset now)
    {
        static JsonElement Get(JsonElement parent,string key) =>
            parent.ValueKind==JsonValueKind.Object && parent.TryGetProperty(key,out var v)?v:default;
        static string Str(JsonElement parent,string key) =>
            Get(parent,key) is {ValueKind:JsonValueKind.String} s ? s.GetString()! : "";
        var sys=Get(Get(body,"context"),"System");
        var session=Get(body,"session");
        var request=Get(body,"request");
        var id=Str(request,"requestId");
        var device=Str(Get(sys,"device"),"deviceId");
        var user=Str(Get(sys,"user"),"userId");
        var sid=Str(session,"sessionId");
        var type=Str(request,"type");
        if(!Enabled || Str(body,"version")!="1.0" || Str(request,"locale")!="it-IT" ||
            type is not ("LaunchRequest" or "IntentRequest" or "SessionEndedRequest") ||
            Str(Get(session,"application"),"applicationId")!=SkillId || Str(Get(sys,"application"),"applicationId")!=SkillId ||
            user=="" || Str(Get(session,"user"),"userId")!=user || device=="" || sid=="" || id.Length is 0 or >512 ||
            Get(request,"timestamp") is not {ValueKind:JsonValueKind.String} stamp ||
            !stamp.TryGetDateTimeOffset(out var at) || Math.Abs((now-at).TotalSeconds)>150) return null;
        lock(gate)
        {
            foreach(var old in seen.Where(x=>x.Value<now).Select(x=>x.Key).ToArray()) seen.Remove(old);
            if(seen.Count>=4096 || !seen.TryAdd(id,at.AddSeconds(150))) return null;
        }
        var intent=Get(request,"intent");
        var answer=Str(Get(Get(intent,"slots"),"risposta"),"value").Trim();
        if(answer.Length>300 || answer.Any(char.IsControl) || !answer.Any(char.IsLetterOrDigit)) answer="";
        var key=Identity.Hash(JsonSerializer.Serialize(new[]{SkillId,user,device}));
        return new(key,Identity.Hash(sid),type,Str(intent,"name"),answer,at);
    }
}
