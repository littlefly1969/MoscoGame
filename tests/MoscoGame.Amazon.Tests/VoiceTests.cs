using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Http;
using MoscoGame.Api;
using MoscoGame.Core;
using Npgsql;

internal static class VoiceTests
{
    private static void Check(bool ok,[System.Runtime.CompilerServices.CallerLineNumber] int line=0)
    {
        if(!ok) throw new Exception($"Voice test failed at {line}.");
    }

    private static void Certificates()
    {
        const string prefix="https://s3.amazonaws.com/echo.api/";
        Check(AlexaRequests.CertificateUrl(prefix+"echo-api-cert.pem")!=null);
        Check(AlexaRequests.CertificateUrl(prefix+"../other.pem")==null);
        Check(AlexaRequests.CertificateUrl(prefix.Replace("https","http")+"a.pem")==null);
        Check(AlexaRequests.CertificateUrl(prefix.Replace(".com",".com:8443")+"a.pem")==null);
        Check(AlexaRequests.CertificateUrl(prefix.Replace(".com",".com.example.org")+"a.pem")==null);
        using var rootKey=RSA.Create(2048);
        var ca=new CertificateRequest("CN=Test",rootKey,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        ca.CertificateExtensions.Add(new X509BasicConstraintsExtension(true,false,0,true));
        var now=DateTimeOffset.UtcNow;
        using var root=ca.CreateSelfSigned(now.AddDays(-1),now.AddDays(1));
        using var key=RSA.Create(2048);
        string Leaf(string host)
        {
            var req=new CertificateRequest("CN=echo-api.amazon.com",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            var san=new SubjectAlternativeNameBuilder();
            san.AddDnsName(host);
            req.CertificateExtensions.Add(san.Build());
            using var cert=req.Create(root,now.AddHours(-1),now.AddHours(1),RandomNumberGenerator.GetBytes(16));
            return cert.ExportCertificatePem();
        }
        var pem=Leaf("echo-api.amazon.com");
        using var chain=new X509Chain();
        chain.ChainPolicy.DisableCertificateDownloads=true;
        chain.ChainPolicy.RevocationMode=X509RevocationMode.NoCheck;
        Check(!AlexaRequests.Trusted(pem,chain));
        chain.ChainPolicy.TrustMode=X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(root);
        Check(!AlexaRequests.Trusted(Leaf("other.example.org"),chain));
        Check(AlexaRequests.Trusted(pem,chain));
        var raw="risposta"u8.ToArray();
        var sig=key.SignData(raw,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        Check(AlexaRequests.Signed(pem,raw,sig));
        raw[0]++;
        Check(!AlexaRequests.Signed(pem,raw,sig));
    }

    private sealed class Clock(DateTimeOffset now):TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>now;
        internal void Advance(int seconds)=>now=now.AddSeconds(seconds);
    }

    private sealed class MissingCertificate:HttpMessageHandler
    {
        internal readonly List<string> Paths=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            Paths.Add(req.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        }
    }

    internal static async Task Run()
    {
        Certificates();
        const string app="amzn1.ask.skill.test";
        using var http=new HttpClient();
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            {["MOSCO_ALEXA_SKILL_ID"]=app}).Build();
        var verifier=new AlexaRequests(http,config);
        var now=DateTimeOffset.UtcNow;
        JsonElement Envelope(string requestId,string skill=app,int seconds=0,string locale="it-IT")
        {
            var application=new {applicationId=skill};
            var user=new {userId="private-account"};
            return JsonSerializer.SerializeToElement(new {version="1.0",session=new {application,user,sessionId="session"},
                context=new {System=new {application,user,device=new {deviceId="private-echo"}}},
                request=new {requestId,locale,type="IntentRequest",timestamp=now.AddSeconds(seconds),
                    intent=new {name="RispostaIntent",slots=new {risposta=new {value="  È Roma  "}}}}});
        }
        var clock=new Clock(now);
        var handler=new MissingCertificate();
        using var client=new HttpClient(handler);
        var ingress=new AlexaRequests(client,config,clock);
        async Task Reject(JsonElement body,string file="bad")
        {
            var req=new DefaultHttpContext().Request;
            req.Headers["SignatureCertChainUrl"]=$"https://s3.amazonaws.com/echo.api/{file}.pem";
            req.Headers["Signature-256"]=Convert.ToBase64String(new byte[256]);
            req.Body=new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(body));
            Check(await ingress.Verify(req)==null);
        }
        await Reject(Envelope("id",skill:"amzn1.ask.skill.other"));
        await Reject(Envelope("id",seconds:-151));
        await Reject(Envelope("id",locale:"en-US"));
        Check(handler.Paths.Count==0);
        await Reject(Envelope("id"));
        clock.Advance(2);
        await Reject(Envelope("id"));
        await Reject(Envelope("id"),"other");
        Check(handler.Paths.SequenceEqual(["/echo.api/bad.pem","/echo.api/other.pem"]));
        clock.Advance(16);
        await Reject(Envelope("id"));
        Check(handler.Paths.Count==3);
        Check(ingress.Parse(Envelope("id"),clock.GetUtcNow())!=null);
        Check(ingress.Parse(Envelope("id"),clock.GetUtcNow())==null);
        Check(verifier.Parse(Envelope("id",skill:"amzn1.ask.skill.other"),now)==null);
        Check(verifier.Parse(Envelope("id",seconds:151),now)==null);
        Check(verifier.Parse(Envelope("id",seconds:-151),now)==null);
        Check(verifier.Parse(Envelope("id",locale:"en-US"),now)==null);
        var input=verifier.Parse(Envelope("id"),now)!;
        Check(input.Answer=="È Roma" && !input.Device.Contains("private"));
        Check(verifier.Parse(Envelope("id"),now)==null);
        var view=new RoomView {Phase="answering",TeamId="a",AnswerTeamId="a",ResponseRemainingMs=5000,Actions=["submit"]};
        Check(AlexaSkill.Allowed(view,"a") && !AlexaSkill.Allowed(view,"b"));
        view.Actions.Clear();
        Check(!AlexaSkill.Allowed(view,"a"));
        view.ControlMode="organizer"; view.OwnerId=view.ViewerId="owner"; view.TeamActions["a"]=["submit"];
        Check(AlexaSkill.Allowed(view,"a"));
        view.ResponseRemainingMs=0;
        Check(!AlexaSkill.Allowed(view,"a"));
        using var db=NpgsqlDataSource.Create("Host=127.0.0.1;Database=unused;Pooling=false");
        using var voice=new AlexaSkill(verifier,db);
        var turn=new AlexaSkill.Turn("room","1-2","a","actor","phone");
        var echo=new AlexaSkill.Destination("remote",input.Device,"output");
        var ticket=voice.Begin(turn,echo,12000).Ticket;
        var poll=new AlexaSkill.Input("poll",turn.Window,turn.Team,ticket);
        void Stale(AlexaSkill.Turn other)
        {
            try {voice.Poll(other,echo,poll);throw new Exception("Stale draft accepted");}
            catch(Fault f) when(f.Status==409) { }
        }
        Stale(turn with {Session="other"});
        Stale(turn with {Team="b"});
        Stale(turn with {Room="different"});
        Stale(turn with {Window="1-3"});
        voice.Accept(input,ticket);
        Check(voice.Poll(turn,echo,poll).State=="opening");
        var launch=JsonSerializer.SerializeToElement(voice.Accept(input with {Type="LaunchRequest"},ticket));
        var directive=launch.GetProperty("response").GetProperty("directives")[0];
        Check(directive.GetProperty("type").GetString()=="Dialog.ElicitSlot");
        using var file=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"it-IT.json")));
        var model=file.RootElement.GetProperty("interactionModel");
        Check(model.GetProperty("languageModel").GetProperty("invocationName").GetString()=="mosco gioco");
        var dialog=model.GetProperty("dialog").GetProperty("intents")[0];
        Check(dialog.GetProperty("name").GetString()==directive.GetProperty("updatedIntent").GetProperty("name").GetString());
        Check(dialog.GetProperty("slots")[0].GetProperty("name").GetString()==directive.GetProperty("slotToElicit").GetString());
        voice.Accept(input with {Session="other"},ticket);
        voice.Accept(input with {Device="different"},ticket);
        voice.Accept(input,"stale-ticket");
        Check(voice.Poll(turn,echo,poll).State=="listening");
        voice.Accept(input,ticket);
        voice.Accept(input with {Answer="replacement"},ticket);
        Check(voice.Poll(turn,echo,poll).Draft=="È Roma");
        Stale(turn);
        var second=echo with {Key="second"};
        var another=voice.Begin(turn,second,5000).Ticket;
        Check(voice.Poll(turn,second,poll with {Ticket=another,Action="cancel"}).State=="closed");
        Console.WriteLine("OK: firma, avvio, modello italiano e isolamento delle bozze vocali.");
    }
}
