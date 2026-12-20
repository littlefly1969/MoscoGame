using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MoscoGame.Api;

// No Amazon credentials or browser session are accepted as proof of a Skill request.
internal sealed class AlexaRequests(HttpClient http, IConfiguration config, TimeProvider? clock=null)
{
    private string SkillId { get; } = config["MOSCO_ALEXA_SKILL_ID"]?.Trim() ?? "";
    internal bool Enabled => ValidId(SkillId);
    internal static bool ValidId(string? id) => Regex.IsMatch(id?.Trim()??"",@"\Aamzn1\.ask\.skill\.[a-zA-Z0-9-]{1,128}\z");
    private readonly Lock gate = new();
    private readonly Dictionary<string,DateTimeOffset> seen = [];
    private readonly SemaphoreSlim fetching = new(1,1);
    private sealed record Cached(Uri Url, string Pem, DateTime Until);
    private readonly TimeProvider time=clock ?? TimeProvider.System;
    private readonly Dictionary<Uri,Cached> certificates=[];
    private readonly Dictionary<Uri,DateTime> failures=[];
    private DateTime nextFetch;

    private void Failed(Uri url)
    {
        if(failures.Count>=64) failures.Remove(failures.MinBy(x=>x.Value).Key);
        failures[url]=time.GetUtcNow().UtcDateTime.AddSeconds(15);
    }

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
            var now=time.GetUtcNow().UtcDateTime;
            if(certificates.TryGetValue(url,out var item) && item.Until>now) return item.Pem;
            // A repeated failure must not consume the next download slot.
            if(failures.TryGetValue(url,out var retry) && retry>now || now<nextFetch) return null;
            nextFetch=now.AddSeconds(1);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(3500);
            try
            {
                var cert=await Download(url,timeout.Token);
                if(cert==null) { Failed(url); return null; }
                failures.Remove(url);
                if(certificates.Count>=4) certificates.Remove(certificates.MinBy(x=>x.Value.Until).Key);
                certificates[url]=cert;
                return cert.Pem;
            }
            catch(Exception e) when(!ct.IsCancellationRequested && e is HttpRequestException or
                IOException or CryptographicException or ArgumentException or OperationCanceledException)
            {
                Failed(url);
                return null;
            }
        }
        finally {fetching.Release();}
    }

    private async Task<Cached?> Download(Uri url,CancellationToken ct)
    {
        // Program registers a no-redirect client. Bound time, fetch rate and response size.
        using var res=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct);
        if(!res.IsSuccessStatusCode) return null;
        await res.Content.LoadIntoBufferAsync(65536,ct);
        var pem=await res.Content.ReadAsStringAsync(ct);
        using var chain=new X509Chain();
        chain.ChainPolicy.DisableCertificateDownloads=true;
        chain.ChainPolicy.RevocationMode=X509RevocationMode.NoCheck;
        if(!Trusted(pem,chain)) return null;
        var expiry=chain.ChainElements.Cast<X509ChainElement>().Min(x=>x.Certificate.NotAfter.ToUniversalTime());
        var limit=time.GetUtcNow().UtcDateTime.AddMinutes(15);
        return new(url,pem,expiry<limit?expiry:limit);
    }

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
            using var doc=JsonDocument.Parse(raw);
            // Reject irrelevant envelopes cheaply. Never claim a request ID until the
            // original bytes have passed signature verification.
            if(!ValidEnvelope(doc.RootElement,time.GetUtcNow(),out _)) return null;
            var pem=await Fetch(url,ct);
            if(pem==null || !Signed(pem,raw,signature)) return null;
            return Parse(doc.RootElement,time.GetUtcNow());
        }
        catch(Exception ex) when(ex is HttpRequestException or CryptographicException or JsonException
            or FormatException or ArgumentException or IOException or OperationCanceledException) { return null; }
    }

    internal sealed record Utterance(string Device,string Session,string Type,string Intent,string Answer,DateTimeOffset At);
    private static JsonElement Get(JsonElement parent,string key) =>
        parent.ValueKind==JsonValueKind.Object && parent.TryGetProperty(key,out var v)?v:default;
    private static string Str(JsonElement parent,string key) =>
        Get(parent,key) is {ValueKind:JsonValueKind.String} s ? s.GetString()! : "";

    private sealed record Envelope(string Id,string Device,string User,string Session,string Type,DateTimeOffset At);

    private bool ValidEnvelope(JsonElement body,DateTimeOffset now,out Envelope envelope)
    {
        envelope=default!;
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
            !stamp.TryGetDateTimeOffset(out var at) || Math.Abs((now-at).TotalSeconds)>150) return false;
        envelope=new(id,device,user,sid,type,at);
        return true;
    }

    internal Utterance? Parse(JsonElement body,DateTimeOffset now)
    {
        if(!ValidEnvelope(body,now,out var envelope)) return null;
        var (id,device,user,sid,type,at)=envelope;
        var request=Get(body,"request");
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
