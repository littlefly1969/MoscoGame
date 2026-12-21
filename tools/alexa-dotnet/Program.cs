using System.Diagnostics;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace MoscoGame.Alexa;

internal sealed class Revoked : Exception { }
internal sealed class Regia : IDisposable
{
    private readonly HttpClient http = new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(25)};
    private readonly string id=Guid.NewGuid().ToString();
    private readonly string origin;
    private readonly string token;
    internal Regia(string origin,string token)
    {
        this.origin=Origin(origin);
        if(!Regex.IsMatch(token,@"^[A-Za-z0-9_-]{43}$"))throw new AlexaFailure("codice regia non valido");
        this.token=token;
    }
    internal static string Origin(string input)
    {
        if(!Uri.TryCreate(input,UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.UserInfo!=""||
            uri.AbsolutePath!="/"||uri.Query!=""||uri.Fragment!="")throw new AlexaFailure("origine regia non valida");
        return uri.GetLeftPart(UriPartial.Authority);
    }
    internal async Task<JsonElement> Post(bool player,string operation,CancellationToken ct,object? body=null,Device? output=null)
    {
        if(player ? operation is not ("poll" or "ack") : operation is not ("identify" or "activate" or "listen" or "ack"))
            throw new AlexaFailure("operazione regia non valida");
        using var request=new HttpRequestMessage(HttpMethod.Post,origin+"/api/"+(player?"player/":"echo/")+operation);
        request.Headers.TryAddWithoutValidation("Authorization","Bearer "+token);
        request.Headers.TryAddWithoutValidation("X-Mosco","1");
        if(player)request.Headers.TryAddWithoutValidation("X-Mosco-Player",id);
        if(player && operation=="poll")
            request.Headers.TryAddWithoutValidation("X-Mosco-Output",output==null?"-":
                Uri.EscapeDataString(Program.Clean(output.Name)+(output.Group?" · gruppo":"")));
        if(!player && operation=="listen" && output is {Group:false})
        {
            // Bind to this output, without sending its serial or account to MoscoGame.
            var marker=System.Security.Cryptography.HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(token),Encoding.UTF8.GetBytes("voice:"+output.Serial));
            request.Headers.TryAddWithoutValidation("X-Mosco-Voice",Convert.ToHexString(marker));
        }
        request.Content=JsonContent.Create(body??new{});
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(player?1800:operation=="listen"?23000:7000);
        using var response=await http.SendAsync(request,timeout.Token);
        if(!player&&response.StatusCode==System.Net.HttpStatusCode.Unauthorized)throw new Revoked();
        if(player&&operation=="ack"&&(int)response.StatusCode==409)return J.Parse("false");
        if(!response.IsSuccessStatusCode)throw new AlexaFailure("regia: "+operation,(int)response.StatusCode);
        return J.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
    }
    public void Dispose()=>http.Dispose();
}
internal sealed record AudioOutput(string Key,string Name,bool Group,bool Current);
internal sealed class OutputPicker
{
    private readonly Dictionary<string,Device> options=new();
    private long expires;
    internal void Clear()=>options.Clear();
    internal AudioOutput[] List(Device[] devices,Profile profile)
    {
        Clear();
        expires=Environment.TickCount64+120000;
        return devices.Take(128).Select(d=>{
            var key=Guid.NewGuid().ToString("N");
            options.Add(key,d);
            return new AudioOutput(key,Program.Clean(d.Name),d.Group,
                d.Serial==profile.DeviceSerial && d.Group==profile.Group);
        }).ToArray();
    }
    internal Device Take(string key,Device[] online)
    {
        var option=options.GetValueOrDefault(key);
        Clear();
        if(option==null || Environment.TickCount64>=expires || !online.Contains(option))
            throw new AlexaFailure("uscita scaduta");
        return option;
    }
}

internal static class Program
{
    internal static string Clean(string s)=>new(s.Where(c=>!char.IsControl(c)&&char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format).Take(80).ToArray());
    private static string Secret(string prompt)
    {
        Console.WriteLine(prompt);
        if(Console.IsInputRedirected)throw new AlexaFailure("serve un terminale interattivo");
        var b=new StringBuilder();
        while(true)
        {
            var k=Console.ReadKey(true);
            if(k.Key==ConsoleKey.Enter)break;
            if(k.Key==ConsoleKey.Escape)throw new AlexaFailure("associazione annullata");
            if(k.Key==ConsoleKey.Backspace){if(b.Length>0)b.Length--;continue;}
            if(!char.IsControl(k.KeyChar)&&b.Length<16384)b.Append(k.KeyChar);
        }
        return b.ToString().Trim();
    }
    private static async Task Pair(string origin,Storage storage,CancellationToken ct)
    {
        if(storage.Exists)throw new AlexaFailure("profilo già presente");
        using var regia=new Regia(origin,Secret("Incolla il codice monouso Echo (input nascosto)."));
        var owner=await regia.Post(false,"identify",ct);
        Console.WriteLine("Regia "+origin+" · "+Clean(owner.Str("owner"))+" · "+Clean(owner.Str("name")));
        Console.WriteLine("Accesso sperimentale non ufficiale. Il refresh token può dare accesso alla sessione Amazon, non soltanto all’Echo. Chi amministra l’host può accedervi. Amazon può bloccare il protocollo. Usa soltanto il tuo account e rimuovi il dispositivo registrato in Amazon per revocarlo.");
        Console.WriteLine("Il proprietario del telecomando può vedere e scegliere anche gli altri Echo e gruppi online di questo account dalla regia. Conferma con SI");
        if(Console.ReadLine()?.Trim()!="SI")return;
        Console.WriteLine("Dominio login: Invio = amazon.com; IT = amazon.it (marketplace sempre italiano).");
        var enrollment=new Enrollment(Console.ReadLine()?.Trim()=="IT"?"amazon.it":"amazon.com");
        Console.WriteLine("Apri nel browser questo indirizzo Amazon; completa accesso e MFA direttamente su Amazon:");
        Console.WriteLine(enrollment.Url);
        Console.WriteLine("Copia l'indirizzo finale /ap/maplanding dalla barra del browser. Non condividerlo.");
        var redirect=Secret("Incolla qui l'indirizzo finale (input nascosto).");
        using var http=Amazon.NewHttp();
        var credentials=await enrollment.Register(http,redirect,ct);
        Console.WriteLine("Registrazione Amazon confermata.");
        using var amazon=new Amazon(credentials);
        var selected=Choose(await amazon.Devices(ct),null)??throw new AlexaFailure("associazione annullata");
        var activated=await regia.Post(false,"activate",ct);
        var token=activated.Str("token");
        using var validation=new Regia(origin,token);
        storage.Save(new(origin,token,selected.Serial,credentials,selected.Group));
        Console.WriteLine("Echo associato. Avvia il servizio.");
    }
    private static Device? Choose(Device[] devices,Profile? current)
    {
        if(devices.Length==0)throw new AlexaFailure("nessun Echo compatibile online");
        for(var i=0;i<devices.Length;i++)
        {
            var d=devices[i];
            var marker=current!=null && current.DeviceSerial==d.Serial && current.Group==d.Group ? " (attuale)" : "";
            Console.WriteLine($"{i+1} {Clean(d.Name)}{(d.Group?" [gruppo]":"")}{marker}");
        }
        Console.WriteLine("Numero dell'uscita audio. Invio annulla la scelta.");
        var answer=Console.ReadLine();
        if(string.IsNullOrWhiteSpace(answer))return null;
        if(!int.TryParse(answer,out var index)||index<1||index>devices.Length)
            throw new AlexaFailure("numero uscita non valido");
        var selected=devices[index-1];
        if(!selected.Group && current==null)return selected;
        if(selected.Group)
            Console.WriteLine("I comandi agiranno su tutto il gruppo. Sceglilo solo se dedicato alla partita.");
        Console.WriteLine("Confermi "+Clean(selected.Name)+" come uscita del telecomando? Digita SI");
        return Console.ReadLine()?.Trim()=="SI"?selected:null;
    }

    private static async Task SelectOutput(string origin,Storage storage,CancellationToken ct)
    {
        if(Console.IsInputRedirected || Console.IsOutputRedirected)throw new AlexaFailure("serve un terminale interattivo");
        var profile=storage.Read();
        if(origin!=profile.Origin)throw new AlexaFailure("origine profilo non corrispondente");
        using var amazon=new Amazon(profile.Registration);
        var selected=Choose(await amazon.Devices(ct),profile);
        if(selected==null){Console.WriteLine("Uscita invariata.");return;}
        ct.ThrowIfCancellationRequested();
        storage.Save(profile with { DeviceSerial=selected.Serial, Group=selected.Group });
        Console.WriteLine("Uscita salvata sul profilo esistente.");
    }

    // A gap can invalidate playback, but must never prevent a subsequent stop.
    internal static bool LostPlayback(long elapsed,bool active,string command) =>
        active && elapsed>4500 && command is not ("stop" or "idle");

    // Inspect only fixed state flags. Do not log account, device or track metadata.
    internal static string PlaybackStatus(JsonElement response)
    {
        var p=response.Get("playerInfo");
        if(p.True("isPlayingInGroup") || p.True("isPlayingInLemur") || p.Str("playingInLemurId").Length>0)
            return "Echo: riproduzione di gruppo";
        if(p.True("isLiveStream"))return "Echo: flusso in diretta";
        var state=p.Str("state") switch
        {
            "PLAYING" => "in riproduzione",
            "PAUSED" => "in pausa",
            _ => null
        };
        if(state==null)return "Echo: nessun lettore attivo rilevato";
        var provider=p.Get("provider").Str("providerName");
        return "Echo: "+state+" · "+(Snapshot.IsAmazonMusic(provider) ? "Amazon Music" : "altra sorgente o sconosciuta");
    }

    internal sealed class Superseded : Exception { }

    // Keep the lease alive during every device operation. In particular a slow
    // read of the playing state must yield immediately to a player's buzz.
    internal static async Task<Outcome?> WhileRequested(
        Func<CancellationToken,Task<Outcome?>> start,Func<CancellationToken,Task<bool>> stillRequested,
        CancellationToken ct,int intervalMs)
    {
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token=lifetime.Token;
        async Task Watch()
        {
            while(true)
            {
                await Task.Delay(intervalMs,token);
                if(!await stillRequested(token))throw new Superseded();
            }
        }
        var playback=start(token);
        var watch=Watch();
        try
        {
            if(await Task.WhenAny(playback,watch)==watch)await watch;
            return await playback;
        }
        finally
        {
            // Join both operations before the device gate can be released.
            lifetime.Cancel();
            try { await Task.WhenAll(playback,watch); }
            catch(Exception) when(lifetime.IsCancellationRequested) { } // Winner propagated above.
        }
    }

    internal static bool SameCommand(JsonElement next,string command,string activity,string window,string trackId) =>
        next.Str("command")==command && next.Str("activity")==activity &&
        next.Str("window")==window && next.Str("trackId")==trackId;

    private static bool Transient(Exception ex)=>ex is OperationCanceledException or HttpRequestException
        or AlexaFailure {Status:408 or >=500 and <=599};

    internal static async Task<JsonElement> Poll(Func<CancellationToken,Task<JsonElement>> request,CancellationToken token)
    {
        try { return await request(token); }
        catch(Exception ex) when(!token.IsCancellationRequested && Transient(ex))
        {
            await Task.Delay(100,token);
            return await request(token);
        }
    }

    private static async Task Serve(string origin,Storage storage,CancellationToken ct)
    {
        var profile=storage.Read();
        if(origin!=profile.Origin)throw new AlexaFailure("origine profilo non corrispondente");
        using var regia=new Regia(origin,profile.Token);
        using var amazon=new Amazon(profile.Registration);
        var picker=new OutputPicker();
        var device=(await amazon.Devices(ct)).SingleOrDefault(x=>x.Serial==profile.DeviceSerial && x.Group==profile.Group);
        if(device==null)Console.Error.WriteLine("Uscita non disponibile. Scegli un Echo online dalla regia.");
        var player=device==null?null:new Player(amazon,device);
        using var gate=new SemaphoreSlim(1,1);
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var signal=linked.Token;
        Console.WriteLine("Telecomando .NET pronto. Nessuna porta di ascolto.");
        async Task SafeSilence()
        {
            if(player==null)return;
            using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(12));
            try{await player.Silence(cleanup.Token);}
            catch{Console.Error.WriteLine("Pausa non confermata: ferma Echo manualmente.");}
        }
        var pausedForVoice=false;
        async Task Automatic()
        {
            string? previous=null; Outcome? outcome=null; var observed=Stopwatch.StartNew();
            var lastPoll=Environment.TickCount64;
            Task<JsonElement> ReadWindow(CancellationToken token)=>Poll(
                t=>regia.Post(true,"poll",t,output:device),token);
            while(!signal.IsCancellationRequested)
            {
                try
                {
                    var cmd=await ReadWindow(signal);
                    if(player==null){await Task.Delay(750,signal);continue;}
                    var command=cmd.Str("command");
                    if(command=="idle")
                    {
                        if(!await gate.WaitAsync(0,signal)){await Task.Delay(600,signal);continue;}
                    }
                    else await gate.WaitAsync(signal);
                    try
                    {
                        if(command!="paused") pausedForVoice=false;
                        var now=Environment.TickCount64;
                        var gap=now-Interlocked.Exchange(ref lastPoll,now);
                        if(LostPlayback(gap,player.Active,command))
                            throw new AlexaFailure("collegamento regia interrotto");
                        if(command=="idle")
                        {
                            if(player.Active)await player.ReleaseIdle(signal);
                            previous=null;outcome=null;
                        }
                        else
                        {
                            picker.Clear();
                            var activity=cmd.Str("activity");var window=cmd.Str("window");var trackId=cmd.Str("trackId");
                            var pos=cmd.Int("positionMs");
                            if(activity.Length==0||window.Length==0||trackId.Length==0||pos<0||pos>3600000)throw new AlexaFailure("comando regia non valido");
                            var song=Song.From(cmd.Get("song"),command=="stop",command!="play");
                            var key=string.Join("|",command,activity,window,trackId);
                            var repeated=key==previous;
                            var watch=command is "listen" or "paused";
                            if(!(watch && repeated && outcome==null && observed.ElapsedMilliseconds<(command=="listen"?1700:3000)))
                            {
                                try
                                {
                                    if(!repeated||outcome==null)
                                    {
                                        previous=key;outcome=null;
                                        var target=player;
                                        // Re-read the authoritative phase before a single recovery command.
                                        async Task<int?> ConfirmPlayback(CancellationToken token)
                                        {
                                            var next=await ReadWindow(token);
                                            Interlocked.Exchange(ref lastPoll,Environment.TickCount64);
                                            if(!SameCommand(next,command,activity,window,trackId))return null;
                                            var at=next.Int("positionMs");
                                            return at is >=0 and <=3600000 ? at : null;
                                        }
                                        outcome=await WhileRequested(
                                            token=>target.Apply(command,activity,song,pos,token,ConfirmPlayback,cmd.True("acceptPlaybackTitle")),
                                            async token=>await ConfirmPlayback(token)!=null,signal,
                                            watch ? 180 : 800);
                                    }
                                }
                                catch(Superseded) { continue; }
                                catch(Exception e) when(e is not Revoked&&!signal.IsCancellationRequested)
                                {
                                    Report(e);
                                    if(command=="stop")throw;
                                    // Let the authoritative stop command silence the speaker.
                                    // A late observation may have lost the race to a buzz.
                                    outcome=new("failed",0);
                                }
                                pausedForVoice=(command=="paused" && outcome==null) || (command=="pause" && outcome?.state=="paused");
                                previous=key;observed.Restart();
                                if(outcome!=null)
                                {
                                    try
                                    {
                                        var ack=await regia.Post(true,"ack",signal,new{activity,window,trackId,
                                            outcome.state,outcome.positionMs,outcome.playbackTitle,outcome.playbackArtist});
                                        if(ack.ValueKind==JsonValueKind.False)
                                        {
                                            // Stale ACK: re-read the command. Do not send an
                                            // unsolicited pause into the next game window.
                                            if(command!="stop")outcome=new("failed",0);
                                            continue;
                                        }
                                    }
                                    catch(Exception ex) when(!signal.IsCancellationRequested && Transient(ex))
                                    {
                                        // The server might have committed this response.
                                        // Re-poll and reuse it only for the identical window.
                                        Report(ex);
                                        continue;
                                    }
                                    if(outcome.playbackTitle!=null)
                                        Console.WriteLine("Echo ha scelto un altro brano. Soluzione aggiornata.");
                                }
                            }
                        }
                    }
                    finally{gate.Release();}
                    await Task.Delay(command=="idle"?600:175,signal);
                }
                catch(Revoked){throw;}
                catch(Exception e) when(!signal.IsCancellationRequested)
                {
                    Report(e);
                    await gate.WaitAsync(signal);
                    try
                    {
                        if(player?.Active==true)
                        {
                            await SafeSilence();
                            // A failed stop needs another verification, never a cached failed ack.
                            outcome=previous?.StartsWith("stop|",StringComparison.Ordinal)==true ? null : new("failed",0);
                        }
                    }finally{gate.Release();}
                    // Do not reissue an uncertain command after losing the bridge.
                    await Task.Delay(1800,signal);
                }
            }
        }
        async Task Manual()
        {
            while(!signal.IsCancellationRequested)
            {
                try
                {
                    var result=await regia.Post(false,"listen",signal,output:device);
                    var job=result.Get("job");var requestId=job.Str("requestId");var action=job.Str("action");
                    if(!Regex.IsMatch(requestId,"^[a-f0-9]{32}$"))continue;
                    var accepted=false;
                    var code="busy";
                    AudioOutput[]? outputs=null;
                    if(await gate.WaitAsync(0,signal))
                    {
                        try
                        {
                            if(action=="voice" && device is {Group:false} && (player?.Active!=true || pausedForVoice))
                            {
                                // Bound the time spent under the same gate as the music heartbeat.
                                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(signal);
                                timeout.CancelAfter(1800);
                                await amazon.LaunchGame(device,timeout.Token);
                                code="requested";
                                accepted=true;
                            }
                            else if(player?.Active==true)code="busy";
                            else if(action is "outputs" or "select")
                            {
                                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(signal);
                                timeout.CancelAfter(6000);
                                var devices=await amazon.Devices(timeout.Token);
                                if(action=="outputs")
                                {
                                    outputs=picker.List(devices,profile);
                                    code="outputs";
                                }
                                else
                                {
                                    var next=picker.Take(job.Str("outputKey"),devices);
                                    var updated=profile with {DeviceSerial=next.Serial,Group=next.Group};
                                    storage.Save(updated);
                                    profile=updated;
                                    device=next;
                                    player=new Player(amazon,next);
                                    code="selected";
                                }
                                accepted=true;
                            }
                            else if(device==null)code="unavailable";
                            else if(action is "play" or "pause" or "next" or "previous")
                            {
                                await amazon.Command(device,action,signal);
                                code="accepted";
                                accepted=true;
                            }
                        }
                        catch(AlexaFailure e) when(e.Status==404 && device!=null && action is ("play" or "pause" or "next" or "previous") && !signal.IsCancellationRequested)
                        {
                            Report(e);
                            code="rejected";
                            // A failed manual command is never repeated or acknowledged as accepted.
                            using var check=CancellationTokenSource.CreateLinkedTokenSource(signal);
                            check.CancelAfter(1400);
                            try { Console.Error.WriteLine(PlaybackStatus(await amazon.Player(device,check.Token))); }
                            catch(Exception read) when(!signal.IsCancellationRequested){Report(read);}
                        }
                        catch(Exception e) when(!signal.IsCancellationRequested)
                        {
                            Report(e);
                            code=action switch
                            {
                                "select" when e is AlexaFailure { Stage:"uscita scaduta" } => "stale",
                                "select" when e is IOException or UnauthorizedAccessException => "storage",
                                "select" or "outputs" => "outputs",
                                _ => "rejected"
                            };
                        }
                        finally{gate.Release();}
                    }
                    await regia.Post(false,"ack",signal,new{requestId,accepted,code,outputs});
                }
                catch(Revoked){throw;}
                catch(Exception e) when(!signal.IsCancellationRequested){Report(e);await Task.Delay(3500,signal);}
            }
        }
        var tasks=new[]{Automatic(),Manual()};
        var revoked=false;
        try{await await Task.WhenAny(tasks);}
        catch(Revoked){revoked=true;}
        finally
        {
            linked.Cancel();
            foreach(var task in tasks)try{await task;}catch(Revoked){revoked=true;}catch(OperationCanceledException){}catch(Exception e){Report(e);}
            await SafeSilence();
            if(revoked){storage.Erase();Console.WriteLine("Revoca locale completata. Rimuovi ORA il dispositivo/app registrato nell’account Amazon: la revoca remota non è verificata.");}
        }
    }
    private static void Report(Exception e)
    {
        // Never log raw exceptions, response bodies, redirect URLs, cookie or token data.
        if(e is Revoked)Console.Error.WriteLine("Codice Echo scaduto o revocato. Generane uno nuovo in regia.");
        else if(e is AlexaFailure a)Console.Error.WriteLine(a.Stage+(a.Status is int n?" (HTTP "+n+")":""));
        else Console.Error.WriteLine(e is OperationCanceledException?"Operazione scaduta.":"Errore di rete o dati non validi.");
    }
    private static async Task<int> Main(string[] args)
    {
        using var cts=new CancellationTokenSource();
        Console.CancelKeyPress+=(_,e)=>{e.Cancel=true;cts.Cancel();};
        using var sig=OperatingSystem.IsLinux()?System.Runtime.InteropServices.PosixSignalRegistration.Create(
            System.Runtime.InteropServices.PosixSignal.SIGTERM,c=>{c.Cancel=true;cts.Cancel();}):null;
        try
        {
            if(args is ["self-test"])
            {
                // The offline test uses synthetic inputs. Keep production diagnostics redacted.
                try { await SelfTest.Run();return 0; }
                catch(Exception error){Console.Error.WriteLine(error.StackTrace);throw;}
            }
            var storage=new Storage("/var/lib/echo-profile","/var/lib/echo-key");
            if(args is ["has-profile"])return storage.Exists?0:1;
            if(args is ["forget-local"]){storage.Erase();Console.WriteLine("Profilo locale eliminato; verifica la revoca del dispositivo nel tuo account Amazon.");return 0;}
            if(args is not [var action,var url])throw new AlexaFailure("uso: pair|select|serve https://regia");
            var origin=Regia.Origin(url);
            if(action=="pair")await Pair(origin,storage,cts.Token);
            else if(action=="select")await SelectOutput(origin,storage,cts.Token);
            else if(action=="serve")await Serve(origin,storage,cts.Token);
            else throw new AlexaFailure("azione non valida");
            return 0;
        }
        catch(OperationCanceledException)when(cts.IsCancellationRequested){return 0;}
        catch(Exception e){Report(e);return 1;}
    }
}
