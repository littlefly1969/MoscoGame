using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace MoscoGame.Alexa;

internal sealed record Song(string Title,string Artist,int DurationMs)
{
    internal static Song From(JsonElement j, bool stop)
    {
        var song=new Song(j.Str("title"),j.Str("artist"),j.Int("durationMs"));
        if (!Label(song.Title)||!Label(song.Artist)||song.DurationMs<(stop?0:1)||song.DurationMs>3600000)
            throw new AlexaFailure("brano non valido");
        return song;
    }
    private static bool Label(string s)=>s.Length is >0 and <=100 && !s.Contains("://")
        && !s.Any(c=>char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format)
        && s.Any(char.IsLetterOrDigit);
    private static string Normal(string s)=>Regex.Replace(Regex.Replace(s.Normalize(NormalizationForm.FormKD),
        @"\p{M}","").ToLowerInvariant(),@"[^\p{L}\p{N}]+"," ").Trim();
    internal bool Matches(Snapshot s)=>Normal(Title)==Normal(s.Title)&&Normal(Artist)==Normal(s.Artist);
}
internal sealed record Snapshot(string Title,string Artist,string Id,string Queue,string Provider,
    string State,int Duration,int Position,bool Muted)
{
    internal static bool IsAmazonMusic(string provider)=>
        Regex.IsMatch(provider,@"^(?:amazon(?:[ ._-]*music)?(?:[ ._-]*(?:unlimited|prime))?|prime[ ._-]*music|cloud[ ._-]*player|amzn[ ._-]*music)$",RegexOptions.IgnoreCase);
    internal static Snapshot From(JsonElement j,Device? output=null)
    {
        var p=j.Get("playerInfo"); var state=p.Str("state");
        var group=p.Str("playingInLemurId");
        var grouped=p.True("isPlayingInGroup") || p.True("isPlayingInLemur") || group.Length>0;
        if (grouped && (output is not {Group:true} || (group.Length>0 && group!=output.Serial)))
            throw new AlexaFailure("gruppo diverso dall'uscita selezionata");
        if (state is not ("PLAYING" or "PAUSED") || p.True("isLiveStream"))
            throw new AlexaFailure("stato musicale non utilizzabile");
        var provider=p.Get("provider").Str("providerName");
        if (!IsAmazonMusic(provider))
            throw new AlexaFailure("sorgente musicale non riconosciuta");
        var progress=p.Get("progress"); var duration=Ms(progress.Get("mediaLength")); var position=Ms(progress.Get("mediaProgress"));
        var title=p.Get("infoText").Str("title"); var artist=p.Get("infoText").Str("subText1"); var id=p.Str("mediaId");
        if (duration<30000||duration>3600000||position>duration||title.Length==0||artist.Length==0||id.Length==0)
            throw new AlexaFailure("metadati Echo incompleti");
        var vol=p.Get("volume");
        return new(title,artist,id,p.Str("queueId"),provider,state,duration,position,vol.True("muted")||vol.Int("volume")==0);
    }
    private static int Ms(JsonElement j)
    {
        if (!double.TryParse(j.ValueKind==JsonValueKind.String?j.GetString():j.ValueKind==JsonValueKind.Number?j.GetRawText():"",
            NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var seconds)||!double.IsFinite(seconds)||seconds<0||seconds>3600)
            throw new AlexaFailure("tempo Echo non valido");
        return (int)Math.Round(seconds*1000);
    }
    internal bool Same(Snapshot s)=>Id==s.Id&&Queue==s.Queue&&Provider==s.Provider&&Title==s.Title&&Artist==s.Artist&&Duration==s.Duration;
}
internal sealed record Outcome(string state,int positionMs);
// Allow the provider to replace stale metadata without issuing another play command.
// Both the game and manual auditions get the full confirmation window after submission.
internal static class EchoStart
{
    internal const int ConfirmationSeconds=15;
    internal const int SubmitSeconds=6;

    internal static async Task<Snapshot> Start(Amazon amazon,Device device,Song song,
        Func<CancellationToken,Task<Snapshot>> read,Action<Snapshot,long> verify,CancellationToken ct)
    {
        using(var send=CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            send.CancelAfter(TimeSpan.FromSeconds(SubmitSeconds));
            await amazon.Play(device,song,send.Token);
        }
        var clock=Stopwatch.StartNew();
        using var confirmation=CancellationTokenSource.CreateLinkedTokenSource(ct);
        confirmation.CancelAfter(TimeSpan.FromSeconds(ConfirmationSeconds));
        AlexaFailure? last=null;
        try
        {
            while(true)
            {
                try
                {
                    var current=await read(confirmation.Token);
                    confirmation.Token.ThrowIfCancellationRequested();
                    verify(current,clock.ElapsedMilliseconds);
                    return current;
                }
                catch(AlexaFailure e) when(e.Status==null){last=e;}
                catch(OperationCanceledException) when(!confirmation.IsCancellationRequested){last=null;}
                // Prompt feedback initially, then reduce status traffic during a slow start.
                await Task.Delay(clock.ElapsedMilliseconds<2000 ? 230 : 600,confirmation.Token);
            }
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested && last!=null)
        {
            throw last;
        }
    }
}

internal sealed class Player(Amazon amazon,Device device)
{
    private Song? song;
    private Snapshot? track;
    private string? activity;
    internal bool Active=>activity!=null;
    private Task<Snapshot> Read(CancellationToken ct)=>ReadCore(ct);
    private async Task<Snapshot> ReadCore(CancellationToken ct)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(1300);
        return Snapshot.From(await amazon.Player(device,limit.Token),device);
    }
    private async Task Command(string command,CancellationToken ct)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(2500);
        await amazon.Command(device,command,limit.Token);
    }
    private async Task<int> Verify(Snapshot expected,string state,int target,int wait,CancellationToken ct)
    {
        var clock=Stopwatch.StartNew();
        do {
            var current=await Read(ct);
            if(expected.Same(current)&&current.State==state&&!current.Muted&&Math.Abs(current.Position-target)<=2000)
                return current.Position;
            if(clock.ElapsedMilliseconds>=wait) break;
            await Task.Delay(110,ct);
        }while(true);
        throw new AlexaFailure("stato o posizione Echo non confermati");
    }
    internal async Task<Outcome?> Apply(string command,string id,Song requested,int position,CancellationToken ct)
    {
        if(command=="stop")
        {
            if(Active && activity!=id) throw new AlexaFailure("attività diversa");
            if(!Active)
            {
                var current=await Read(ct);
                if(current.State=="PLAYING")
                {
                    if(!requested.Matches(current))throw new AlexaFailure("controlla Echo manualmente");
                    await Command("pause",ct);
                    if((await Read(ct)).State!="PAUSED")throw new AlexaFailure("pausa non confermata");
                }
            }
            else await Silence(ct);
            Clear();
            return new("stopped",0);
        }
        if(command=="play")
        {
            if(Active||position!=0)throw new AlexaFailure("Echo già occupato");
            song=requested;activity=id;
            var current=await EchoStart.Start(amazon,device,requested,Read,(candidate,_)=>{
                if(candidate.State!="PLAYING" || !requested.Matches(candidate))
                    throw new AlexaFailure("brano non confermato");
            },ct);
            if(current.Muted || current.Position>2000 || current.Duration-current.Position<requested.DurationMs)
                throw new AlexaFailure("inizio o durata brano non confermati");
            track=current;
            return new("playing",current.Position);
        }
        if(!Active)
        {
            var current=await Read(ct);
            if(command=="listen"||current.State!="PAUSED"||!requested.Matches(current))throw new AlexaFailure("ripristina il brano");
            song=requested;track=current;activity=id;
        }
        if(activity!=id||song==null||track==null||!requested.Matches(track))throw new AlexaFailure("attività o brano cambiati");
        switch(command)
        {
            case "resume":
                var paused=await Read(ct);
                if(!track.Same(paused)||paused.State!="PAUSED"||paused.Muted||Math.Abs(paused.Position-position)>1000)
                    throw new AlexaFailure("posizione iniziale non confermata");
                await Command("play",ct);
                return new("playing",await Verify(track,"PLAYING",position,1750,ct));
            case "pause":
                if((await Read(ct)).State!="PAUSED")await Command("pause",ct);
                return new("paused",await Verify(track,"PAUSED",position,810,ct));
            case "paused": await Verify(track,"PAUSED",position,0,ct);return null;
            case "listen": await Verify(track,"PLAYING",position,0,ct);return null;
            default: throw new AlexaFailure("comando sconosciuto");
        }
    }
    private void Clear(){song=null;track=null;activity=null;}
    internal async Task ReleaseIdle(CancellationToken ct)
    {
        if(!Active)return;
        await Silence(ct);
        Clear();
    }
    internal async Task Silence(CancellationToken ct)
    {
        if(!Active)return;
        // A timeout does not imply the previous playback command failed. Fail closed.
        await Command("pause",ct);
        await Task.Delay(500,ct);
        if((await Read(ct)).State!="PAUSED")
        {
            await Command("pause",ct);
            if((await Read(ct)).State!="PAUSED")throw new AlexaFailure("ferma Echo manualmente");
        }
        // Only stop or idle may release the reservation after confirming the pause.
    }
}

internal sealed record TrackLabel(string Title,string Artist);

// Auditions are separate from the game clock. Only the open owner page can ask
// us to advance, and only while its previously verified recording still plays.
internal sealed class Audition(Amazon amazon,Device device)
{
    private Snapshot? recording;
    private string? session;
    internal void Reset(){recording=null;session=null;}

    internal static string Diagnostic(Exception error) => error switch
    {
        OperationCanceledException => "timeout",
        AlexaFailure {Status:401 or 403} => "auth",
        AlexaFailure a => a.Stage switch
        {
            "servizi musicali Alexa" or "Amazon Music non disponibile" => "provider",
            "validazione brano Alexa" or "ricerca musicale non validata" => "search",
            "avvio brano Alexa" => "launch",
            "gruppo diverso dall'uscita selezionata" => "group",
            "sorgente musicale non riconosciuta" => "source",
            "tempo Echo non valido" or "metadati Echo incompleti" => "metadata",
            "brano diverso" => "different",
            "audio disattivato" => "muted",
            "inizio non confermato" => "restart",
            "sequenza interrotta" => "changed",
            _ => "state"
        },
        _ => "network"
    };

    private async Task<Snapshot> Read(CancellationToken ct)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(1400);
        return Snapshot.From(await amazon.Player(device,limit.Token),device);
    }

    internal static void Verify(Song song,Snapshot current,long elapsed)
    {
        if(current.State!="PLAYING")throw new AlexaFailure("stato musicale non utilizzabile");
        if(!song.Matches(current))throw new AlexaFailure("brano diverso");
        if(current.Muted)throw new AlexaFailure("audio disattivato");
        if(current.Position>elapsed+5000 || current.Position>=current.Duration)
            throw new AlexaFailure("inizio non confermato");
    }

    internal async Task<(string Code,int RemainingMs)> Start(string request,Song song,string? after,CancellationToken ct,
        Action<TrackLabel>? mismatch=null)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(EchoStart.SubmitSeconds+EchoStart.ConfirmationSeconds+4));
        if(after!=null)
        {
            if(after!=session || recording==null)throw new AlexaFailure("sequenza interrotta");
            var playing=await Read(limit.Token);
            if(!recording.Same(playing) || playing.State!="PLAYING" || playing.Muted)
                throw new AlexaFailure("sequenza interrotta");
            int remaining=playing.Duration-playing.Position;
            if(remaining>2000)return ("waiting",remaining);
            await Task.Delay(remaining,limit.Token);
        }
        Reset();
        // Keep only display labels, only for this request. A transient mismatch
        // followed by a confirmed match must not be reported.
        TrackLabel? observed=null;
        try
        {
            var current=await EchoStart.Start(amazon,device,song,Read,(candidate,elapsed)=>{
                observed=candidate.State=="PLAYING" && mismatch!=null &&
                    candidate.Title.Length<=256 && candidate.Artist.Length<=256
                    ? new TrackLabel(candidate.Title,candidate.Artist) : null;
                Verify(song,candidate,elapsed);
            },limit.Token);
            recording=current;session=request;
            return ("verified",current.Duration-current.Position);
        }
        catch(AlexaFailure ex) when(ex.Stage=="brano diverso" && observed!=null)
        {
            mismatch?.Invoke(observed);
            throw;
        }
    }
}
