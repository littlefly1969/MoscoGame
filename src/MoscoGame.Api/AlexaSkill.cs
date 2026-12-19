using System.Security.Cryptography;
using MoscoGame.Core;
using Npgsql;

namespace MoscoGame.Api;

// Ephemeral hand-off on the same single server as the Echo command channels.
// Alexa can only fill a private draft. It has no path to the game's submit action.
internal sealed class AlexaSkill(AlexaRequests requests, NpgsqlDataSource pool) : IDisposable
{
    internal sealed record Pair(string Code);
    internal sealed record Input(string Action,string Window,string TeamId,string? Ticket=null);
    internal sealed record Destination(string Id,string Key,string Output);
    internal sealed record Turn(string Room,string Window,string Team,string Actor,string Session);
    internal sealed record Progress(string Ticket,string State,string? Draft=null);
    private sealed record Pin(string Device,DateTimeOffset Until);
    private sealed class Attempt(Turn turn, Destination echo, DateTimeOffset now,int ms)
    {
        internal readonly Turn Turn=turn;
        internal readonly Destination Echo=echo;
        internal readonly string Ticket=Identity.Id();
        internal readonly DateTimeOffset Since=now, Until=now.AddMilliseconds(Math.Min(ms,25000));
        internal string? Session;
        internal string? Draft;
        internal bool Closed;
        internal bool Manual;
    }

    private readonly Lock gate=new();
    private readonly Dictionary<string,Pin> pins=[];
    private readonly Dictionary<string,Attempt> live=[];
    private readonly Dictionary<string,DateTimeOffset> cooldown=[];
    private readonly CancellationTokenSource stop=new();

    internal void StartCleanup()
    {
        _=Sweep(stop.Token);
    }
    private async Task Sweep(CancellationToken ct)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(5));
        try { while(await timer.WaitForNextTickAsync(ct)) lock(gate) Prune(DateTimeOffset.UtcNow); }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) { }
    }
    public void Dispose() { stop.Cancel(); stop.Dispose(); }
    private void Prune(DateTimeOffset now)
    {
        foreach(var key in pins.Where(p=>p.Value.Until<=now).Select(p=>p.Key).ToArray()) pins.Remove(key);
        foreach(var key in live.Where(p=>p.Value.Until<=now).Select(p=>p.Key).ToArray()) live.Remove(key);
        foreach(var key in cooldown.Where(p=>p.Value<=now).Select(p=>p.Key).ToArray()) cooldown.Remove(key);
    }

    internal static bool Allowed(RoomView v,string team) =>
        !v.Simultaneous && team.Length>0 &&
        (v.Phase=="answering" && v.AnswerTeamId==team && v.ResponseRemainingMs>0 ||
         v.Phase=="playing" && v.Game is "mime" or "lips" && v.CurrentTeamId==team && v.RemainingMs>0) &&
        (v.ControlMode=="organizer" ? v.OwnerId==v.ViewerId && v.TeamActions.GetValueOrDefault(team)?.Contains("submit")==true
                                    : v.TeamId==team && v.Actions.Contains("submit"));

    internal static async Task<Destination?> Assigned(NpgsqlConnection db,string room) =>
        (await db.Rows("""
            SELECT e.id,e.voice_key,e.voice_output FROM echo_remotes e JOIN rooms r ON r.id=e.room_id
            JOIN music_players p ON p.id=e.id
            WHERE r.id=$1 AND NOT r.lab AND r.owner_id=e.owner_id AND e.expires IS NULL
              AND e.voice_key IS NOT NULL AND e.voice_output IS NOT NULL
              AND (p.room_id IS NULL OR p.room_id=r.id)
            ORDER BY (p.room_id IS NULL),e.name,e.id LIMIT 1
            """,r=>new Destination(r.GetString(0),r.GetString(1),r.GetString(2)),room)).SingleOrDefault();

    private async Task<object> PairDevice(string id,Pair input,Actor owner)
    {
        await using var db=await pool.OpenConnectionAsync();
        if(await db.Scalar("SELECT id FROM echo_remotes WHERE id=$1 AND owner_id=$2 AND expires IS NULL",id,owner.Id)==null)
            throw Fault.Denied();
        if(input.Code=="")
        {
            await db.Exec("UPDATE echo_remotes SET voice_key=NULL,voice_output=NULL WHERE id=$1 AND owner_id=$2",id,owner.Id);
            Forget(id);
            return new {paired=false};
        }
        if(!requests.Enabled) throw Fault.Denied();
        var output=EchoRemote.VoiceOutput(id) ?? throw new Fault(409,"Usa il connettore .NET aggiornato con un Echo singolo e online.");
        Pin? pin;
        lock(gate)
        {
            Prune(DateTimeOffset.UtcNow);
            if(input.Code is not {Length:8} || !input.Code.All(char.IsAsciiDigit) || !pins.Remove(input.Code,out pin))
                throw Fault.Invalid("Codice errato o scaduto. Di’ «Alexa, apri mosco gioco» sull’Echo da collegare.");
        }
        try
        {
            if(await db.Exec("""
                UPDATE echo_remotes SET voice_key=$3,voice_output=$4
                WHERE id=$1 AND owner_id=$2 AND expires IS NULL AND voice_key IS NULL
                """,id,owner.Id,pin.Device,output)!=1) throw Fault.Stale();
        }
        catch(PostgresException e) when(e.SqlState==PostgresErrorCodes.UniqueViolation)
        { throw new Fault(409,"Echo già collegato. Scollega la voce dal vecchio telecomando."); }
        return new {paired=true};
    }

    internal void Forget(string remote)
    {
        lock(gate)
        {
            foreach(var key in live.Where(x=>x.Value.Echo.Id==remote).Select(x=>x.Key).ToArray()) live.Remove(key);
        }
    }

    private async Task<Progress> Phone(string id,Input input,Actor actor,CancellationToken ct)
    {
        if(!requests.Enabled) throw Fault.Denied();
        if(input.Action is not ("start" or "poll" or "cancel")) throw Fault.Invalid("Comando vocale non valido.");
        Destination echo;
        RoomView view;
        await using(var db=await pool.OpenConnectionAsync(ct))
        {
            await Identity.Access(db,actor,id);
            var match=await Rooms.Load(db,id,false);
            await Rooms.VerifyGuest(db,id,actor);
            view=Engine.View(match,actor.Id,DateTimeOffset.UtcNow);
            if(input.TeamId is not {Length:>0} || !Allowed(view,input.TeamId)) throw Fault.Denied();
            if(view.Window!=input.Window) throw Fault.Stale();
            echo=await Assigned(db,id) ?? throw new Fault(409,"Voce non disponibile. Scrivi la risposta.");
        }
        var turn=new Turn(id,input.Window,input.TeamId,actor.Id,actor.SessionKey);
        if(input.Action=="start")
        {
            var progress=Begin(turn,echo,view.Phase=="answering"?view.ResponseRemainingMs:view.RemainingMs);
            _=Launch(echo,progress.Ticket);
            return progress;
        }
        return Poll(turn,echo,input);
    }

    internal Progress Begin(Turn turn,Destination echo,int ms)
    {
        lock(gate)
        {
            var now=DateTimeOffset.UtcNow;
            Prune(now);
            if(cooldown.ContainsKey(echo.Key)) throw new Fault(429,"Attendi un istante prima di riprovare.");
            if(live.Count>=512 || ms<=0) throw Fault.Stale();
            var attempt=new Attempt(turn,echo,now,ms);
            live[echo.Key]=attempt;
            cooldown[echo.Key]=now.AddSeconds(3);
            return new(attempt.Ticket,"opening");
        }
    }

    private async Task Launch(Destination echo,string ticket)
    {
        try { await EchoRemote.LaunchVoice(echo.Id,echo.Output,stop.Token); }
        catch(Exception ex) when(ex is Fault or OperationCanceledException or ObjectDisposedException)
        {
            lock(gate)
                if(live.TryGetValue(echo.Key,out var a) && a.Ticket==ticket) a.Manual=true;
        }
    }

    internal Progress Poll(Turn turn,Destination echo,Input input)
    {
        lock(gate)
        {
            Prune(DateTimeOffset.UtcNow);
            if(!live.TryGetValue(echo.Key,out var a) || a.Echo!=echo || a.Turn!=turn || input.Ticket!=a.Ticket)
                throw Fault.Stale();
            if(input.Action=="cancel" || a.Closed)
            {
                live.Remove(echo.Key);
                return input.Action=="poll" && a.Draft!=null ? new(a.Ticket,"ready",a.Draft) : new(a.Ticket,"closed");
            }
            return new(a.Ticket,a.Session!=null?"listening":a.Manual?"manual":"opening");
        }
    }

    private static object Say(string text) => new {version="1.0",response=new
        {shouldEndSession=true,outputSpeech=new {type="PlainText",text}}};

    private static object Ask(string text) => new {version="1.0",response=new {
        shouldEndSession=false, outputSpeech=new {type="PlainText",text},
        reprompt=new {outputSpeech=new {type="PlainText",text="Ripeti la risposta oppure di’ annulla."}},
        directives=new[]{new {type="Dialog.ElicitSlot",slotToElicit="risposta",updatedIntent=new {
            name="RispostaIntent",confirmationStatus="NONE",
            slots=new {risposta=new {name="risposta",confirmationStatus="NONE"}}}}}
    }};

    private object OfferPin(string device)
    {
        if(pins.Count>=128) return Say("Riprova tra poco.");
        foreach(var old in pins.Where(p=>p.Value.Device==device).Select(p=>p.Key).ToArray()) pins.Remove(old);
        string code;
        do {code=RandomNumberGenerator.GetString("0123456789",8);} while(pins.ContainsKey(code));
        pins.Add(code,new(device,DateTimeOffset.UtcNow.AddMinutes(2)));
        string[] names=["zero","uno","due","tre","quattro","cinque","sei","sette","otto","nove"];
        var digits=string.Join(", ",code.Select(c=>names[c-'0']));
        return Say($"Per collegare questo Echo inserisci in regia il codice {digits}. Ripeto. {digits}.");
    }

    private async Task<object> Handle(AlexaRequests.Utterance u)
    {
        if(u.Type=="SessionEndedRequest")
        {
            lock(gate) if(live.TryGetValue(u.Device,out var a) && a.Session==u.Session) a.Closed=true;
            return new {version="1.0",response=new {}};
        }
        await using var db=await pool.OpenConnectionAsync();
        var remote=await db.Scalar("SELECT id FROM echo_remotes WHERE voice_key=$1 AND expires IS NULL",u.Device);
        Attempt? pending;
        lock(gate)
        {
            Prune(DateTimeOffset.UtcNow);
            if(remote==null && u.Type=="LaunchRequest") return OfferPin(u.Device);
            live.TryGetValue(u.Device,out pending);
        }
        if(pending==null || pending.Echo.Id!=remote || await Assigned(db,pending.Turn.Room)!=pending.Echo)
            return Say("Premi prima Rispondi con Alexa sul telefono della squadra.");
        var m=await Rooms.Load(db,pending.Turn.Room,false);
        var v=Engine.View(m,pending.Turn.Actor,DateTimeOffset.UtcNow);
        if(v.Window!=pending.Turn.Window || !Allowed(v,pending.Turn.Team))
            return Say("Il turno è terminato.");
        return Accept(u,pending.Ticket);
    }

    internal object Accept(AlexaRequests.Utterance u,string ticket)
    {
        lock(gate)
        {
            Prune(DateTimeOffset.UtcNow);
            if(!live.TryGetValue(u.Device,out var a) || a.Ticket!=ticket || a.Closed || u.At<a.Since.AddSeconds(-1))
                return Say("Richiesta scaduta.");
            if(u.Type=="LaunchRequest")
            {
                if(a.Session!=null && a.Session!=u.Session) return Say("Ascolto già avviato.");
                a.Session=u.Session;
                return Ask("Dimmi la risposta.");
            }
            if(a.Session!=u.Session) return Say("Riprova dal telefono.");
            if(u.Intent is "AMAZON.StopIntent" or "AMAZON.CancelIntent" or "AMAZON.NavigateHomeIntent")
            {
                a.Closed=true;
                return Say("Annullato.");
            }
            if(u.Intent!="RispostaIntent" || u.Answer=="")
                return Ask("Di’ la soluzione, per esempio, rispondo Roma. Oppure di’ annulla.");
            a.Draft=u.Answer;
            a.Closed=true;
            return Say("Conferma sul telefono.");
        }
    }

    internal static void Map(WebApplication app)
    {
        app.Services.GetRequiredService<AlexaSkill>().StartCleanup();
        app.MapPost("/api/alexa/skill",async (HttpContext ctx,AlexaRequests verifier,AlexaSkill skill)=>{
            if(!verifier.Enabled) return Results.NotFound();
            var utterance=await verifier.Verify(ctx.Request);
            if(utterance==null) return Results.BadRequest();
            return Results.Json(await skill.Handle(utterance));
        });
        app.MapPost("/api/echo/{id}/voice",async (string id,Pair input,HttpContext ctx,Identity auth,AlexaSkill skill)=>
            await skill.PairDevice(id,input,await auth.Authenticate(ctx)));
        app.MapPost("/api/rooms/{id}/voice",async (string id,Input input,HttpContext ctx,Identity auth,AlexaSkill skill)=>
            await skill.Phone(id,input,await auth.Authenticate(ctx,allowGuest:true),ctx.RequestAborted));
    }
}
