using System.Security.Cryptography;
using System.Net;
using System.Text;
using System.Text.Json;
namespace MoscoGame.Alexa;
internal static class SelfTest
{
    internal static async Task Run()
    {
        static void Check(bool value){if(!value)throw new Exception("Test failed");}
        static void Reject(Action action){try{action();}catch(AlexaFailure){return;}throw new Exception("Expected rejection");}
        var flow=new Enrollment();
        Check(flow.Url.StartsWith("https://www.amazon.com/ap/register?"));
        Check(flow.Url.Contains("code_challenge_method=S256"));
        Check(flow.ParseRedirect("https://www.amazon.com/ap/maplanding?openid.oa2.authorization_code=abc%2Bdef")=="abc+def");
        Reject(()=>flow.ParseRedirect("https://www.amazon.com.evil.example/ap/maplanding?openid.oa2.authorization_code=x"));
        Reject(()=>flow.ParseRedirect("https://www.amazon.com/ap/maplanding?openid.oa2.authorization_code=x&openid.oa2.authorization_code=y"));
        Reject(()=>flow.ParseRedirect("http://www.amazon.com/ap/maplanding?openid.oa2.authorization_code=x"));
        Reject(()=>flow.ParseRedirect("https://www.amazon.it/ap/maplanding?openid.oa2.authorization_code=x"));
        Reject(()=>Regia.Origin("https://example.com/other"));
        Check(Regia.Origin("https://example.com/")=="https://example.com");
        Reject(()=>Song.From(J.Parse("""{"title":"https://example.com","artist":"X","durationMs":1000}"""),false));
        var s=Snapshot.From(J.Parse("""{"playerInfo":{"state":"PLAYING","provider":{"providerName":"Amazon Music"},"progress":{"mediaLength":180,"mediaProgress":1.5},"infoText":{"title":"Café","subText1":"Artist"},"mediaId":"x","queueId":"q","volume":{"volume":20}}}"""));
        var replacing=new NewRecording(s);
        Check(!replacing.Confirmed(s,0) && !replacing.Confirmed(s with {Position=2000},700));
        var next=s with {Id="new",Title="Diversa",Artist="",Position=0};
        Check(!replacing.Confirmed(next,800) && !replacing.Confirmed(next,1300));
        Check(!replacing.Confirmed(next with {Position=1000,Muted=true},1800));
        Check(!replacing.Confirmed(next,2000) && replacing.Confirmed(next with {Position=1000},2700));
        int polls=0;
        var poll=await Program.Poll(_=>++polls==1 ? throw new HttpRequestException() :
            Task.FromResult(J.Parse("""{"command":"pause"}""")),CancellationToken.None);
        Check(polls==2 && poll.Str("command")=="pause");
        Check(s.Position==1500&&s.Duration==180000&&new Song("Cafe","Artist",5000).Matches(s));
        // Player answer tolerance must never be applied to provider metadata.
        Check(!new Song("Il Café","Artist",5000).Matches(s));
        Check(!new Song("Cafe","Artst",5000).Matches(s));
        Check(!new Song("Nuvole","Artist",5000).Matches(s with {Title="Nuvloe"}));
        var outputs=Amazon.AudioDevices(J.Parse("""
            {"devices":[
                {"deviceFamily":"ECHO","online":true,"serialNumber":"solo","accountName":"Dot","deviceType":"t1","deviceOwnerCustomerId":"owner"},
                {"deviceFamily":"WHA","online":true,"serialNumber":"group","accountName":"Cinema","deviceType":"t2","deviceOwnerCustomerId":"owner"},
                {"deviceFamily":"WHA","online":false,"serialNumber":"off","accountName":"Off","deviceType":"t3","deviceOwnerCustomerId":"owner"},
                {"deviceFamily":"OTHER","online":true,"serialNumber":"other","accountName":"Other","deviceType":"t4","deviceOwnerCustomerId":"owner"}
            ]}
            """));
        Check(outputs.Length==2 && !outputs[0].Group && outputs[1].Group);
        var grouped=J.Parse("""{"playerInfo":{"state":"PLAYING","playingInLemurId":"group","provider":{"providerName":"Amazon Music"},"progress":{"mediaLength":180,"mediaProgress":1},"infoText":{"title":"Title","subText1":"Artist"},"mediaId":"x"}}""");
        Reject(()=>Snapshot.From(grouped,outputs[0]));
        Reject(()=>Snapshot.From(grouped,outputs[1] with {Serial="another"}));
        Check(Snapshot.From(grouped,outputs[1]).State=="PLAYING");
        var tmp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        try{
            var storage=new Storage(Path.Combine(tmp,"data"),Path.Combine(tmp,"key"));
            var profile=new Profile("https://example.com",new string('a',43),outputs[0].Serial,new("fake-refresh","serial","amazon.com","amazon.it"));
            storage.Save(profile);Check(storage.Read()==profile);
            var menu=new OutputPicker();
            Check(menu.List(outputs,profile with {DeviceSerial="offline"}).All(i=>!i.Current));
            var items=menu.List(outputs,profile);
            Check(items[1].Group && !items[1].Current && items[0].Current);
            Check(items.All(i=>Guid.TryParseExact(i.Key,"N",out _)));
            Reject(()=>menu.Take(outputs[1].Serial,outputs));
            Reject(()=>menu.Take(menu.List(outputs,profile)[1].Key,[outputs[0]]));
            Reject(()=>menu.Take(menu.List(outputs,profile)[1].Key,[outputs[1] with { Name="Changed" }]));
            var key=menu.List(outputs,profile)[1].Key;
            Check(menu.Take(key,outputs)==outputs[1]);
            Reject(()=>menu.Take(key,outputs));
            var selected=profile with { DeviceSerial=outputs[1].Serial,Group=true };
            storage.Save(selected);
            Check(storage.Read()==selected && storage.Read().Registration==profile.Registration);
            var path=Path.Combine(tmp,"data","native-profile.bin");var bytes=File.ReadAllBytes(path);
            bytes[^1]^=1;File.WriteAllBytes(path,bytes);
            try{storage.Read();throw new Exception("Expected authentication failure");}catch(CryptographicException){}
            storage.Erase();Check(!storage.Exists);
        }finally{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}
        Check(Program.LostPlayback(5000,true,"listen"));
        Check(!Program.LostPlayback(5000,true,"stop"));
        Check(!Program.LostPlayback(5000,true,"idle"));
        Check(Program.PlaybackStatus(J.Parse("""{"playerInfo":{"isPlayingInGroup":true}}""")).Contains("gruppo"));
        Check(Program.PlaybackStatus(J.Parse("""{"playerInfo":{"state":"PLAYING","provider":{"providerName":"Amazon Music"}}}"""))=="Echo: in riproduzione · Amazon Music");
        Check(Program.PlaybackStatus(J.Parse("""{"playerInfo":{"state":"PAUSED","provider":{"providerName":"private"}}}"""))=="Echo: in pausa · altra sorgente o sconosciuta");
        Check(Program.PlaybackStatus(J.Parse("{}")).Contains("nessun lettore"));
        await Protocol();
        Console.WriteLine("Self-test Alexa .NET: OK");
    }
    private sealed class Fake(Func<HttpRequestMessage,Task<HttpResponseMessage>> send):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)=>send(request);
    }
    private static HttpResponseMessage Reply(string json,HttpStatusCode status=HttpStatusCode.OK)=>
        new(status){Content=new StringContent(json,Encoding.UTF8,"application/json")};
    private static void Assert(bool value){if(!value)throw new Exception("Protocol test failed");}
    private static async Task Protocol()
    {
        var flow=new Enrollment();
        using var http=new HttpClient(new Fake(async request=>{
            Assert(request.RequestUri!.Host=="api.amazon.com"&&request.RequestUri.AbsolutePath=="/auth/register");
            var payload=J.Parse(await request.Content!.ReadAsStringAsync());
            var auth=payload.Get("auth_data");
            var device=payload.Get("registration_data");
            var client=auth.Str("client_id");
            Assert(Encoding.ASCII.GetString(Convert.FromHexString(client))==
                device.Str("device_serial")+"#"+device.Str("device_type"));
            Assert(flow.Url.Contains("openid.oa2.client_id=device%3A"+client+"&"));
            Assert(auth.Str("authorization_code")=="test-code");
            var hash=Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(auth.Str("code_verifier"))))
                .TrimEnd('=').Replace('+','-').Replace('/','_');
            Assert(flow.Url.Contains("code_challenge="+hash));
            return Reply("""{"response":{"success":{"tokens":{"bearer":{"refresh_token":"fake-token"}}}}}""");
        }));
        var ct=CancellationToken.None;
        const string redirect="https://www.amazon.com/ap/maplanding?openid.oa2.authorization_code=test-code";
        var credentials=await flow.Register(http,redirect,ct);
        Assert(credentials.RefreshToken=="fake-token"&&credentials.Marketplace=="amazon.it");
        try{await flow.Register(http,redirect,ct);throw new Exception("Expected replay rejection");}catch(AlexaFailure){}
        await TestDiscovery(credentials);
        long staleUntil=0;var startPosition=1;
        var startPaused=false;var resumeCalls=0;var failures=0;var stalePause=false;
        bool alternate=false, playingAlternate=false, previewTimeout=false, commandTimeout=false;
        var readings=new Queue<(string state,int position)>();
        var launches=0;var sequenceCalls=0;var commands=0;var exchanges=0;var discovery=0;var paused=false;var seconds=1;
        using var amazon=new Amazon(credentials,jar=>new HttpClient(new Fake(async request=>{
            var uri=request.RequestUri!;
            if(uri.AbsolutePath=="/ap/exchangetoken/cookies")
            {
                exchanges++;
                Assert(uri.Host=="www.amazon.it"&&request.Method==HttpMethod.Post);
                var form=await request.Content!.ReadAsStringAsync();
                Assert(form.Contains("domain=.amazon.it")&&form.Contains("source_token=fake-token"));
                return Reply("""{"response":{"tokens":{"cookies":{".amazon.it":[{"Name":"csrf","Value":"test-csrf"},{"Name":"session-id","Value":"test-session"}]}}}}""");
            }
            Assert(request.Headers.GetValues("csrf").Single()=="test-csrf");
            Assert(request.Headers.GetValues("Origin").Single()=="https://alexa.amazon.it");
            if(uri.AbsolutePath=="/api/endpoints")
            {
                discovery++;
                Assert(request.Method==HttpMethod.Get && uri.Host=="alexa.amazon.it");
                return Reply("""{"retailDomain":"amazon.it","websiteApiUrl":"https://eu-api-alexa.amazon.it/"}""");
            }
            Assert(uri.Host=="eu-api-alexa.amazon.it" && uri.Scheme=="https");
            Assert(jar!.GetCookies(uri)["session-id"]?.Value=="test-session");
            Assert(jar.GetCookies(new Uri("https://www.amazon.it")).Count==0);
            if(uri.AbsolutePath=="/api/devices-v2/device")
                return Reply("""{"devices":[{"serialNumber":"echo","deviceType":"type","deviceOwnerCustomerId":"owner","accountName":"Salotto","online":true,"deviceFamily":"ECHO"}]}""");
            if(uri.AbsolutePath=="/api/behaviors/entities")
                return Reply("""{"entities":[{"id":"music","displayName":"Amazon Music","availability":"AVAILABLE"}]}""");
            if(uri.AbsolutePath=="/api/np/player")
            {
                if(failures>0){failures--;return Reply("{}",HttpStatusCode.ServiceUnavailable);}
                var wasPaused=paused||stalePause;
                stalePause=false;
                var (state,position)=readings.TryDequeue(out var next)?next:(wasPaused?"PAUSED":"PLAYING",seconds);
                return Reply(JsonSerializer.Serialize(new {playerInfo=new {state,
                    provider=new {providerName="Amazon Music"},progress=new {mediaLength=180,mediaProgress=position},
                    infoText=new {title=playingAlternate?"Altra canzone":Environment.TickCount64<staleUntil?"Last song":"Title",
                        subText1=playingAlternate?"Altro gruppo":"Artist"},mediaId=playingAlternate?"new-song":"song",queueId="queue",volume=new {volume=20}}}));
            }
            var body=J.Parse(await request.Content!.ReadAsStringAsync());
            if(uri.AbsolutePath=="/api/behaviors/operation/validate")
            {
                var payload=J.Parse(body.Str("operationPayload"));
                Assert(payload.Str("locale")=="it-IT" && payload.Str("searchPhrase")=="Title Artist");
                return Reply("""{"result":"VALID","operationPayload":"{}"}""");
            }
            if(uri.AbsolutePath=="/api/behaviors/preview")
            {
                Assert(body.Str("behaviorId")=="PREVIEW");
                var node=J.Parse(body.Str("sequenceJson")).Get("startNode");
                if(node.Str("type")=="Alexa.TextCommand")
                {
                    var p=node.Get("operationPayload");
                    Assert(node.Str("skillId")=="amzn1.ask.1p.tellalexa" && p.Str("text")=="apri mosco gioco");
                    Assert(p.Str("deviceSerialNumber")=="echo" && p.Str("locale")=="it-IT" && p.Str("customerId")=="owner");
                    launches++;
                }
                else
                {
                    sequenceCalls++;paused=startPaused;seconds=startPosition;playingAlternate=alternate;
                    if(previewTimeout)throw new TaskCanceledException();
                }
                return Reply("{}");
            }
            if(uri.AbsolutePath=="/api/np/command")
            {
                commands++;
                if(body.Str("type")=="PlayCommand"){paused=false;resumeCalls++;}
                else {Assert(body.Str("type")=="PauseCommand");paused=true;}
                if(commandTimeout)throw new TaskCanceledException();
                return Reply("{}");
            }
            throw new Exception("Unexpected mock request");
        })));
        var device=(await amazon.Devices(ct)).Single();
        await amazon.LaunchGame(device,ct);
        try { await amazon.LaunchGame(device with {Group=true},ct); throw new Exception("Group accepted"); }
        catch(AlexaFailure) { }
        Assert(launches==1);
        await amazon.Play(device,new Song("Title","Artist",5000),ct);
        await amazon.Command(device,"pause",ct);
        Assert(sequenceCalls==1&&commands==1&&exchanges==1&&discovery==1);
        var player=new Player(amazon,device);
        var song=new Song("Title","Artist",5000);
        Assert((await player.Apply("play","round",song,0,ct))?.state=="playing");
        await player.ReleaseIdle(ct);
        Assert(!player.Active && paused && commands==2);
        await player.ReleaseIdle(ct);
        Assert(commands==2);
        Assert((await player.Apply("play","next",song,0,ct))?.state=="playing");
        Assert((await player.Apply("stop","next",song,0,ct))?.state=="stopped" && !player.Active);
        // The player can load a track without starting it. A fresh request
        // allows one resume, never another search or a second recovery.
        int reads=0;
        Task<int?> Confirm(CancellationToken _) {reads++;return Task.FromResult<int?>(seconds*1000);}
        startPaused=true;
        var searches=sequenceCalls;
        Assert((await player.Apply("play","loaded",song,0,ct,_=>Task.FromResult<int?>(0)))?.state=="playing");
        Assert(resumeCalls==1 && sequenceCalls==searches+1);
        paused=true;
        try { await player.Apply("listen","loaded",song,1000,ct,Confirm);throw new Exception("Recovery repeated"); }
        catch(AlexaFailure) {Assert(reads==0 && resumeCalls==1);}
        await player.ReleaseIdle(ct);

        startPaused=false;
        failures=1;
        Assert((await player.Apply("play","recovery",song,0,ct))?.state=="playing");
        failures=1;
        await player.Apply("listen","recovery",song,1000,ct,Confirm);
        stalePause=true;
        await player.Apply("listen","recovery",song,1000,ct,Confirm);
        readings.Enqueue(("PAUSED",1));
        readings.Enqueue(("PAUSED",1));
        await player.Apply("listen","recovery",song,1000,ct,Confirm);
        readings.Enqueue(("PAUSED",2));
        readings.Enqueue(("PAUSED",3));
        await player.Apply("listen","recovery",song,2000,ct,Confirm);
        Assert(readings.Count==0 && !paused);
        Assert(reads==0 && resumeCalls==1);
        paused=true;seconds=4;
        // A buzz changes the requested phase before the second poll.
        var stale=await player.Apply("listen","recovery",song,4000,ct,_=>Task.FromResult<int?>(null));
        Assert(stale==null && resumeCalls==1 && paused);
        await player.Apply("listen","recovery",song,4000,ct,Confirm);
        Assert(resumeCalls==2 && !paused && reads==1 && sequenceCalls==searches+2);
        // A stale pause before a buzz cannot suppress the explicit command.
        // A moving playhead must settle before the response clock starts.
        int sent=commands;
        readings.Enqueue(("PAUSED",4));
        readings.Enqueue(("PAUSED",5));
        seconds=5;
        Assert((await player.Apply("pause","recovery",song,4000,ct))?.positionMs==5000);
        Assert(paused && commands==sent+1 && readings.Count==0);
        readings.Enqueue(("PLAYING",5));
        await player.Apply("paused","recovery",song,5000,ct);
        Assert(commands==sent+1);
        await player.ReleaseIdle(ct);
        Console.WriteLine("OK: Echo delayed status, loaded pause, one recovery, stale window and single search.");
        var before=sequenceCalls;
        staleUntil=Environment.TickCount64+6200;
        int heartbeats=0;
        var started=await Program.WhileRequested(
            token=>player.Apply("play","slow-round",song,0,token),
            _=>Task.FromResult(++heartbeats>0),ct,800);
        Assert(started?.state=="playing" && heartbeats>=2 && sequenceCalls==before+1);
        await player.ReleaseIdle(ct);

        var same=J.Parse("""{"command":"play","activity":"a","window":"w","trackId":"t"}""");
        Assert(Program.SameCommand(same,"play","a","w","t"));
        Assert(!Program.SameCommand(same,"play","a","next","t"));
        Assert(!Program.SameCommand(same,"play","b","w","t"));
        Assert(!Program.SameCommand(same,"play","a","w","next"));
        Assert(!Program.SameCommand(same,"pause","a","w","t"));
        var cancelled=false;
        try
        {
            await Program.WhileRequested(async token=>{
                try { await Task.Delay(Timeout.Infinite,token); }
                finally { cancelled=token.IsCancellationRequested; }
                return null;
            },_=>Task.FromResult(false),ct,50);
            throw new Exception("Stale start accepted");
        }
        catch(Program.Superseded){Assert(cancelled);}
        Assert(EchoStart.ConfirmationSeconds==15);
        // The provider accepted the search but the response was lost. Keep the
        // existing player, even if Amazon chose another song. Never replay it.
        alternate=previewTimeout=true;
        readings.Enqueue(("PAUSED",2)); // pre-search
        readings.Enqueue(("PLAYING",0));
        readings.Enqueue(("PLAYING",0));
        readings.Enqueue(("PLAYING",1));
        var replacement=await player.Apply("play","alternate",song,0,ct,acceptPlaybackTitle:true);
        Assert(replacement is {state:"playing", playbackTitle:"Altra canzone", playbackArtist:"Altro gruppo"} &&
            sequenceCalls==before+2 && !paused);
        var played=new Song(replacement!.playbackTitle!,replacement.playbackArtist!,5000);
        await player.Apply("listen","alternate",played,1000,ct);
        var commandsBefore=commands;
        commandTimeout=true;
        Assert((await player.Apply("pause","alternate",played,1000,ct))?.state=="paused");
        Assert((await player.Apply("resume","alternate",played,1000,ct))?.state=="playing");
        commandTimeout=false;
        Assert(commands==commandsBefore+2);
        await player.ReleaseIdle(ct);
        alternate=previewTimeout=false;
        Console.WriteLine("OK: stale grant, polling retry, lost preview, verified alternate title and resumed playback.");
        staleUntil=long.MaxValue;
        try
        {
            await player.Apply("play","different",song,0,ct);
            throw new Exception("Wrong song accepted");
        }
        catch(AlexaFailure ex){Assert(ex.Stage=="brano non confermato");}
        Assert(sequenceCalls==before+3);
        player=new Player(amazon,device);
        staleUntil=0;
        startPosition=3;
        try
        {
            await player.Apply("play","late-round",song,0,ct);
            throw new Exception("Late playback accepted");
        }
        catch(AlexaFailure ex){Assert(ex.Stage=="inizio o durata brano non confermati");}
    }

    private static async Task TestDiscovery(Credentials credentials)
    {
        const string site="alexa.amazon.it";
        const string region="eu-api-alexa.amazon.it";
        foreach (var (url,market,expected) in new[]
        {
            ("https://"+region,"amazon.it",region),
            ("https://"+site,"amazon.it",site),
            ("https://"+region+".example.org","amazon.it",site),
            ("https://"+region+"@example.org","amazon.it",site),
            ("http://"+region,"amazon.it",site),
            ("https://"+region+"/unexpected","amazon.it",site),
            ("https://"+region,"amazon.com",site),
            ("","amazon.it",site)
        })
        {
            int posts=0,reads=0;
            using var api=new Amazon(credentials,jar=>new HttpClient(new Fake(async request=>
            {
                var uri=request.RequestUri!;
                if(uri.AbsolutePath=="/ap/exchangetoken/cookies")
                    return Reply("""{"response":{"tokens":{"cookies":{".amazon.it":[{"Name":"csrf","Value":"simulated"}]}}}}""");
                if(uri.AbsolutePath=="/api/endpoints")
                {
                    reads++;
                    Assert(uri.Host==site && request.Method==HttpMethod.Get);
                    return url=="" ? Reply("{}",HttpStatusCode.NotFound) :
                        Reply(JsonSerializer.Serialize(new {websiteApiUrl=url, retailDomain=market}));
                }
                Assert(uri.Host==expected && uri.AbsolutePath=="/api/np/command");
                Assert(uri.Query=="?deviceSerialNumber=group&deviceType=groupType");
                Assert(request.Method==HttpMethod.Post && jar!.GetCookies(uri)["csrf"]?.Value=="simulated");
                var body=J.Parse(await request.Content!.ReadAsStringAsync());
                Assert(body.Str("type")=="NextCommand");
                posts++;
                return Reply("""{"error":"UnsupportedProvider","message":"private-value"}""",HttpStatusCode.NotFound);
            })));
            try
            {
                await api.Command(new Device("group","groupType","owner","name",true),"next",CancellationToken.None);
                throw new Exception("Expected 404");
            }
            catch(AlexaFailure ex)
            {
                Assert(ex.Status==404 && ex.Stage.Contains("UnsupportedProvider") && !ex.Stage.Contains("private-value"));
                Assert(posts==1 && reads==1);
            }
        }
    }
}
