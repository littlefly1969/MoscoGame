using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace MoscoGame.Alexa;

internal sealed record Song(string Title,string Artist,int DurationMs)
{
    internal static Song From(JsonElement j, bool stop, bool allowMissingArtist=false)
    {
        var song=new Song(j.Str("title"),j.Str("artist"),j.Int("durationMs"));
        if (!Label(song.Title)||(!Label(song.Artist) && !(allowMissingArtist && song.Artist==""))||
            song.DurationMs<(stop?0:1)||song.DurationMs>3600000)
            throw new AlexaFailure("brano non valido");
        return song;
    }
    internal static bool Label(string s)=>s.Length is >0 and <=200 && !s.Contains("://") &&
        !s.Contains('<') && !s.Contains('>') && !s.Contains("data:",StringComparison.OrdinalIgnoreCase)
        && !s.Any(c=>char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format)
        && s.Any(char.IsLetterOrDigit);
    private static string Normal(string s)=>Regex.Replace(Regex.Replace(s.Normalize(NormalizationForm.FormKD),
        @"\p{M}","").ToLowerInvariant(),@"[^\p{L}\p{N}]+"," ").Trim();
    internal bool Matches(Snapshot s)=>Normal(Title)==Normal(s.Title)&&(Artist.Length==0 || Normal(Artist)==Normal(s.Artist));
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
        if (duration<30000||duration>3600000||position>duration||!Song.Label(title)||
            artist.Length>0 && !Song.Label(artist)||id.Length==0)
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
    internal bool Same(Snapshot s)=>Id==s.Id&&Queue==s.Queue&&Provider==s.Provider&&Title==s.Title&&
        (Artist==s.Artist||Artist==""||s.Artist=="")&&Duration==s.Duration;
}
internal sealed record Outcome(string state,int positionMs,string? playbackTitle=null,string? playbackArtist=null);

// A search can return a different recording. Reject pre-search metadata and
// require a fresh, advancing playhead before trusting an alternate answer.
internal sealed class NewRecording(Snapshot? before)
{
    private Snapshot? first;
    private long observedAt;
    internal bool Confirmed(Snapshot current,long elapsed)
    {
        if(current.State!="PLAYING" || current.Muted || current.Position>4000 ||
            before!=null && current.Id==before.Id && current.Queue==before.Queue)
        {
            first=null;
            return false;
        }
        if(first==null || !first.Same(current) || first.Position>current.Position)
        {
            first=current.Position<=2000 ? current : null;
            observedAt=elapsed;
            return false;
        }
        var advance=current.Position-first.Position;
        var delta=elapsed-observedAt;
        return delta>=400 && advance>=200 && advance<=delta+1000;
    }
}
// Allow the provider to replace stale metadata without issuing another play command.
internal static class EchoStart
{
    internal const int ConfirmationSeconds=15;
    internal const int SubmitSeconds=10;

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
                catch(AlexaFailure e) when(e.Status is null or 408 or >=500 and <=599){last=e;}
                catch(HttpRequestException){last=null;}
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
    private Snapshot? track;
    private string? activity;
    internal bool Active=>activity!=null;
    private bool recoveryUsed;
    private bool pauseConfirmed;
    // A single missed status read must not stop an otherwise healthy player.
    // Retry reads only. Authorisation failures, wrong sources and invalid
    // tracks remain errors. A parent deadline cancels both attempts.
    private async Task<Snapshot> Read(CancellationToken ct)
    {
        try { return await ReadCore(ct); }
        catch(Exception ex) when(!ct.IsCancellationRequested && ex is
            (OperationCanceledException or HttpRequestException or AlexaFailure {Status:408 or 429 or >=500 and <=599}
             or AlexaFailure {Stage:"metadati Echo incompleti" or "stato musicale non utilizzabile" or "tempo Echo non valido"}))
        {
            await Task.Delay(130,ct);
            return await ReadCore(ct);
        }
    }
    private async Task<Snapshot> ReadCore(CancellationToken ct)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(1300);
        return Snapshot.From(await amazon.Player(device,limit.Token),device);
    }
    private async Task Command(string command,CancellationToken ct)
    {
        pauseConfirmed=false;
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(2500);
        try { await amazon.Command(device,command,limit.Token); }
        catch(Exception ex) when(!ct.IsCancellationRequested && ex is
            (OperationCanceledException or HttpRequestException or AlexaFailure {Status:408 or >=500 and <=599}))
        {
            // A lost response can follow a successful command. Each automatic
            // caller must now verify the requested state on the speaker.
        }
    }
    private async Task<int> Verify(Snapshot expected,string state,int target,int wait,CancellationToken ct,
        bool stablePause=false)
    {
        var clock=Stopwatch.StartNew();
        int? pausedAt=null;
        do {
            var current=await Read(ct);
            if(!expected.Same(current)||current.Muted) throw new AlexaFailure("brano o volume cambiato");
            if(current.State==state && Math.Abs(current.Position-target)<=2000)
            {
                if(!stablePause || pausedAt==current.Position)return current.Position;
                pausedAt=current.Position;
            }
            else pausedAt=null;
            if(clock.ElapsedMilliseconds>=wait) break;
            // The provider may round position down to whole seconds. Two
            // equal readings in the same second cannot prove a stable pause.
            await Task.Delay(pausedAt!=null?1050:150,ct);
        }while(true);
        throw new AlexaFailure("stato o posizione Echo non confermati");
    }
    // Only resume a stationary, positively identified Amazon track. Check the
    // game again after sampling: someone may have buzzed or paused.
    private async Task<bool?> Recover(Snapshot paused,int target,Func<CancellationToken,Task<int?>>? confirm,CancellationToken ct)
    {
        if(recoveryUsed || confirm==null || paused.Muted || paused.State!="PAUSED" || paused.Duration-paused.Position<1000 ||
            Math.Abs(paused.Position-target)>1000)return false;
        var current=await confirm(ct);
        ct.ThrowIfCancellationRequested();
        if(current==null)return null; // Another command now owns the window.
        if(Math.Abs(paused.Position-current.Value)>=2000)return false;
        recoveryUsed=true;
        await Command("play",ct);
        return true;
    }

    private async Task Listen(Snapshot expected,int target,Func<CancellationToken,Task<int?>>? confirm,CancellationToken ct)
    {
        var clock=Stopwatch.StartNew();
        Snapshot? first=null;
        bool stationary=true;
        // The cloud can return the same cached PAUSED flag several times.
        // Progress is evidence only during an already confirmed listening
        // window. It must never acknowledge a play, resume or pause command.
        foreach(int delay in new[]{0,300,750})
        {
            if(delay>0)await Task.Delay(delay,ct);
            var sample=await Read(ct);
            if(!expected.Same(sample)||sample.Muted)throw new AlexaFailure("brano o volume cambiato");
            first??=sample;
            bool aligned=Math.Abs(sample.Position-target-clock.ElapsedMilliseconds)<=2000;
            if(sample.State=="PLAYING" && aligned)return;
            int change=sample.Position-first.Position;
            if(aligned && first.State=="PAUSED" && Math.Abs(first.Position-target)<=2000 &&
                change>=200 && change<=clock.ElapsedMilliseconds+1000)return;
            stationary &= sample.State=="PAUSED" && change==0;
        }
        if(stationary && first!=null)
        {
            var resumed=await Recover(first,target,confirm,ct);
            if(resumed==null)return;
            if(resumed.Value) { await Verify(expected,"PLAYING",first.Position,2200,ct); return; }
        }
        throw new AlexaFailure("ascolto non confermato");
    }

    internal async Task<Outcome?> Apply(string command,string id,Song requested,int position,CancellationToken ct,
        Func<CancellationToken,Task<int?>>? confirm=null,bool acceptPlaybackTitle=false)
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
            Snapshot? before=null;
            if(acceptPlaybackTitle)
            {
                // Idle speakers frequently have no usable player metadata.
                try { before=await ReadCore(ct); }
                catch(Exception e) when(!ct.IsCancellationRequested &&
                    e is AlexaFailure or HttpRequestException or OperationCanceledException) { }
            }
            var recording=new NewRecording(before);
            activity=id;
            Snapshot? previous=null;
            var stable=Stopwatch.StartNew();
            async Task<Snapshot> Starting(CancellationToken token)
            {
                var s=await Read(token);
                if(s.State=="PAUSED" && !s.Muted && s.Position<=1000 && requested.Matches(s) &&
                    s.Duration-s.Position>=requested.DurationMs)
                {
                    if(previous==null || !previous.Same(s) || previous.Position!=s.Position)stable.Restart();
                    else if(stable.ElapsedMilliseconds>=1000)await Recover(s,0,confirm,token);
                    previous=s;
                }
                else previous=null;
                return s;
            }
            var current=await EchoStart.Start(amazon,device,requested,Starting,(candidate,elapsed)=>{
                var match=requested.Matches(candidate);
                if(match ? candidate.State!="PLAYING" : !acceptPlaybackTitle || !recording.Confirmed(candidate,elapsed))
                    throw new AlexaFailure("brano non confermato");
                if (candidate.Muted || match && candidate.Position>2000 || candidate.Duration-candidate.Position<requested.DurationMs)
                    throw new AlexaFailure("inizio o durata brano non confermati");
            },ct);
            track=current;
            return requested.Matches(current) ? new("playing",current.Position)
                : new("playing",current.Position,current.Title,current.Artist);
        }
        bool restoring=!Active;
        if(restoring)
        {
            var current=await Read(ct);
            if(command=="listen"||current.State!="PAUSED"||!requested.Matches(current))throw new AlexaFailure("ripristina il brano");
            track=current;activity=id;
        }
        if(activity!=id||track==null||!requested.Matches(track))throw new AlexaFailure("attività o brano cambiati");
        switch(command)
        {
            case "resume":
                var paused=await Read(ct);
                if(!track.Same(paused)||paused.State!="PAUSED"||paused.Muted||Math.Abs(paused.Position-position)>1000)
                    throw new AlexaFailure("posizione iniziale non confermata");
                await Command("play",ct);
                return new("playing",await Verify(track,"PLAYING",position,2600,ct));
            case "pause":
                // PauseCommand is explicit, never a toggle. A stale PAUSED
                // reading must not suppress the command after a buzz.
                if(!restoring)await Command("pause",ct);
                var at=await Verify(track,"PAUSED",position,3000,ct,stablePause:true);
                pauseConfirmed=true;
                return new("paused",at);
            case "paused": await Verify(track,"PAUSED",position,1200,ct);return null;
            case "listen": await Listen(track,position,confirm,ct);return null;
            default: throw new AlexaFailure("comando sconosciuto");
        }
    }
    private void Clear(){track=null;activity=null;recoveryUsed=pauseConfirmed=false;}
    internal async Task ReleaseIdle(CancellationToken ct)
    {
        if(!Active)return;
        await Silence(ct);
        Clear();
    }
    internal async Task Silence(CancellationToken ct)
    {
        if(!Active)return;
        // A correct answer often ends the turn with the speaker already
        // paused. Read it again instead of sending an extra PauseCommand.
        if(pauseConfirmed && (await Read(ct)).State=="PAUSED")return;
        // A timeout does not imply the previous playback command failed. Fail closed.
        await Command("pause",ct);
        await Task.Delay(500,ct);
        if((await Read(ct)).State!="PAUSED")
        {
            await Command("pause",ct);
            if((await Read(ct)).State!="PAUSED")throw new AlexaFailure("ferma Echo manualmente");
        }
        pauseConfirmed=true;
        // Only stop or idle may release the reservation after confirming the pause.
    }
}
