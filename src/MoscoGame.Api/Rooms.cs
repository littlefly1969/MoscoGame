using MoscoGame.Core;
using Microsoft.AspNetCore.SignalR;
using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MoscoGame.Api;

public record RoomName(string Name);
public record RequestInfo(string RequestId, long? Revision, bool Generate, string? CardId, string? Topic, int? Difficulty, string? Provider = null, string? PlayerId = null,
    PartyProfile? Profile=null, bool MusicConsent=false,
    string PortraitScope="all", string Category="", bool PersonArchive=false, bool EchoSong=false,
    SketchFilter? SketchFilter=null, bool SongClues=false, bool SongArchive=false,
    Dictionary<string,GameSource>? Sources=null,bool LabMusicConsent=false);
public record DeviceTeam(string TeamId, string? ControllerId = null);
public record ControllerName(string Name);
public record Press(string RequestId, string Window);
public record DeviceStatus(string Window, string Mode, int RemainingMs, bool Armed, bool Won);

public sealed partial class Rooms(NpgsqlDataSource pool, IHubContext<GameHub> hub,
    ILogger<Rooms> logger, IConfiguration config, ChatLink chat)
{
    internal static async Task<Match> Load(NpgsqlConnection db, string id, bool locked)
    {
        var raw = await db.Scalar("SELECT state::text FROM rooms WHERE id=$1 AND schema_version=1" +
            (locked ? " FOR UPDATE" : ""),id) ?? throw Fault.Denied();
        return JsonSerializer.Deserialize<Match>(raw,Db.Json)!;
    }

    // Share the indexed due queue between game clocks and player liveness.
    private static DateTimeOffset? NextCheck(Match m)
    {
        if (m.Phase=="manualCountdown") return m.ManualDue;
        if (m.Board!=null && m.CancelVote==null && m.Phase is "countdown" or "preparing" or "roundEnd")
            return m.Board.Due;
        var ticks = m.Phase == "answering" ? m.ResponseTicks : m.TotalTicks;
        if (Engine.UntilFinalTicks(m) is long untilFinal) ticks=Math.Min(ticks,untilFinal);
        var due = Engine.FeedbackDue(m) ?? m.ClockStartedAt?.AddTicks(ticks);
        if (!Monitoring(m)) return due;
        var now = DateTimeOffset.UtcNow;
        var check = now.AddSeconds(1);
        if (m.MusicPendingSince is {} pending)
        {
            var deadline=pending.AddSeconds(MusicDeadlineSeconds(m.Phase));
            if (deadline<check) check=deadline;
        }
        return due<check ? due : check;
    }

    private async Task Commit(NpgsqlConnection db, NpgsqlTransaction tx, Match m, string actor,
        string kind, string requestId, DeviceStatus? result=null)
    {
        // Choosing the song validates Echo. Only hold the device once the captain starts.
        // A discarded start has no playback to checkpoint. Invalidate even a silent player.
        if (m.Game=="music" && (kind=="skipSong" || m.Phase=="manualReady" || m.Phase=="suspended" && m.SuspendedPhase=="manualReady"))
            await db.Exec("UPDATE music_players SET room_id=NULL WHERE room_id=$1",m.Id);
        m.Revision++;
        await RecordStatistics(db,m);
        var due = NextCheck(m);
        await db.Exec("""
            UPDATE rooms SET state=$2::jsonb, updated=now(), due=$3::timestamptz WHERE id=$1
            """,m.Id,JsonSerializer.Serialize(m,Db.Json),(object?)due ?? DBNull.Value);
        await QueueTurn(db,m);
        if (m.Phase is "finished" or "roundEnd" && m.Game=="morph" &&
            m.Card?.Frames.FirstOrDefault()?.StartsWith("portrait:",StringComparison.Ordinal)==true)
        {
            // Only the revealed endpoint survives the end of the round.
            var keep=m.RoundOutcome=="cancelled" ? "" : m.Card.Frames[^1];
            await db.Exec("DELETE FROM portrait_frames WHERE room_id=$1 AND frame_key<>$2",m.Id,keep);
        }
        if (m.Phase == "finished")
            await db.Exec("DELETE FROM devices WHERE room_id=$1",m.Id);
        await db.Exec("""
            INSERT INTO commands(room_id,actor,request_id,kind,revision,result)
            VALUES($1,$2,$3,$4,$5,$6::jsonb)
            """,m.Id,actor,requestId,kind,m.Revision,JsonSerializer.Serialize(result,Db.Json));
        await tx.CommitAsync();
        try { await hub.Clients.Group(m.Id).SendAsync("Changed",m.Revision); }
        catch (Exception ex) { logger.LogWarning(ex,"Notifica non recapitata, recupero via GET."); }
    }

    internal async Task Tick(string id)
    {
        await using var db = await pool.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        var m = await Load(db,id,true);
        if (m.Board!=null && (m.Phase=="roundEnd" || Engine.BetweenTurns(m.Phase)))
        {
            var updated=await BoardTick(db,tx,m,DateTimeOffset.UtcNow);
            if(updated!=null) await Commit(db,tx,updated,"system","board-tick",Identity.Id());
            return;
        }
        if (await Advance(db,m,DateTimeOffset.UtcNow))
            await Commit(db,tx,m,"system","tick",Identity.Id());
        else if (Monitoring(m) && !Engine.BetweenTurns(m.Phase))
        {
            await db.Exec("UPDATE rooms SET due=$2 WHERE id=$1",id,NextCheck(m)!.Value);
            await tx.CommitAsync();
        }
    }

    // A transfer can invalidate the session between authentication and a
    // locked command or a fresh view. The seat ID survives, its secret does not.
    internal static async Task VerifyGuest(NpgsqlConnection db,string id,Actor actor)
    {
        if (actor.Role == "guest" && await db.Scalar("""
            SELECT guest_id FROM sessions WHERE guest_id=$1 AND room_id=$2 AND digest=$3 AND expires>clock_timestamp()
            """,actor.Id,id,actor.SessionKey) is null) throw Fault.Unauthorized();
    }

    private static bool ChangesRoster(string type) => type is "team" or "join" or "addPlayer" or "removePlayer";

    internal async Task<JsonObject> View(string id, Actor actor, string? labSeat=null)
    {
        await using var db = await pool.OpenConnectionAsync();
        if (labSeat!=null) actor=await ResolveSeat(db,id,labSeat,actor);
        else await Identity.Access(db,actor,id);
        if (actor.Role == "tv")
            await db.Exec("UPDATE rooms SET tv_seen=clock_timestamp() WHERE id=$1 AND (tv_seen IS NULL OR tv_seen<now()-interval '1 second')",id);
        var m = await Load(db,id,false);
        if (Engine.Tick(m,DateTimeOffset.UtcNow))
        {
            await Tick(id);
            m = await Load(db,id,false);
        }
        var now = DateTimeOffset.UtcNow;
        if (labSeat==null) await VerifyGuest(db,id,actor);
        var v = Engine.View(m,actor.Id,now);
        var devices = await db.Rows("""
            SELECT d.team_id, (d.controller_id IS NULL OR coalesce(c.last_seen > clock_timestamp()-interval '25 seconds',false))
            FROM devices d LEFT JOIN controllers c ON d.controller_id=c.id
            WHERE d.room_id=$1 AND d.expires>now()
            """, r=>new { TeamId=r.GetString(0),Active=r.GetBoolean(1) },id);
        var deviceTeams = devices.Select(d=>d.TeamId).ToList();
        var activeDeviceTeams = devices.Where(d=>d.Active && m.ControlMode!="organizer").Select(d=>d.TeamId).ToList();
        if (activeDeviceTeams.Contains(v.TeamId)) v.Actions.Remove("buzz");
        await ResolveFrame(db,id,v.Card);
        await ResolveFrame(db,id,v.LastCard);
        var lab=labSeat!=null;
        var code="";
        if (!lab && (actor.Id==m.OwnerId || actor.Role=="tv"))
            (lab,code)=(await db.Rows("SELECT lab,code FROM rooms WHERE id=$1",
                r=>(r.GetBoolean(0),r.GetString(1)),id)).SingleOrDefault();
        if (lab) v.Actions.RemoveAll(ChangesRoster);
        var json = JsonSerializer.SerializeToNode(v,Db.Json)!.AsObject();
        json["isOwner"] = m.OwnerId == actor.Id;
        json["code"] = lab || (actor.Role=="tv" && m.Phase!="lobby") ? "" : code;
        if (lab) json["lab"]=true;
        var respondent=v.AnswerTeamId.Length>0?v.AnswerTeamId:v.CurrentTeamId;
        if(!lab && AlexaSkill.Allowed(v,respondent) && AlexaRequests.ValidId(config["MOSCO_ALEXA_SKILL_ID"])
            && await AlexaSkill.Assigned(db,id)!=null) json["voiceAvailable"]=true;
        json["deviceTeams"] = JsonSerializer.SerializeToNode(deviceTeams);
        json["activeDeviceTeams"] = JsonSerializer.SerializeToNode(activeDeviceTeams);
        if (actor.Id == m.OwnerId)
        {
            var deck = await ReadDeck(db,m);
            if(m.Board==null && deck.Repeat==null && v.Actions.Contains("repeat"))
                json["actions"]=JsonSerializer.SerializeToNode(v.Actions.Where(a=>a!="repeat"),Db.Json);
            json["trialSettings"]=JsonSerializer.SerializeToNode(m.Trials,Db.Json);
            if (m.BoardSettings is {} boardSettings)
                json["boardSettings"]=JsonSerializer.SerializeToNode(boardSettings,Db.Json);
            json["sourceSettings"]=JsonSerializer.SerializeToNode(deck.Preferences,Db.Json);
            json["generationProfile"]=JsonSerializer.SerializeToNode(deck.Profile,Db.Json);
            if (deck.Result!=null)
                json["generationResult"]=JsonSerializer.SerializeToNode(deck.Result.Public(),Db.Json);
            json["controllers"] = lab ? new JsonArray() : JsonSerializer.SerializeToNode(await Inventory(db,actor.Id));
        }
        json["serverNow"] = now;
        return json;
    }

    private static async Task<object> Inventory(NpgsqlConnection db, string ownerId) =>
        await db.Rows("""
                SELECT c.id,c.name,d.room_id,d.team_id,coalesce(c.last_seen > now()-interval '30 seconds',false),
                       r.state->>'name'
                FROM controllers c LEFT JOIN devices d ON d.controller_id=c.id
                LEFT JOIN rooms r ON r.id=d.room_id
                WHERE c.owner_id=$1 ORDER BY c.name
                """,r=>new {id=r.GetString(0),name=r.GetString(1),roomId=r.IsDBNull(2)?"":r.GetString(2),
                    teamId=r.IsDBNull(3)?"":r.GetString(3),online=r.GetBoolean(4),
                    roomName=r.IsDBNull(5)?"":r.GetString(5)},ownerId);

    private static Match NewRoom(string? value, Actor actor)
    {
        var name = value?.Trim() ?? "";
        if (name.Length is < 1 or > 60 || name.Any(char.IsControl))
            throw Fault.Invalid("Scegli un nome di 1–60 caratteri.");
        return Engine.Create(Identity.Id(),name,actor.Id);
    }

    // The owner lock serializes concurrent creations. Simulations have their own quota.
    private async Task InsertRoom(NpgsqlConnection db, Match m, bool lab)
    {
        var settings = await db.Scalar("SELECT game_settings::text FROM accounts WHERE id=$1 FOR UPDATE",m.OwnerId);
        if (settings != null)
            Engine.ApplyGameSettings(m, JsonSerializer.Deserialize<GameSettings>(settings, Db.Json)!);
        var quota = lab ? config.GetValue("MaxActiveLabsPerOwner",2) : config.GetValue("MaxActiveRoomsPerOwner",20);
        // The legacy column is NOT NULL and unique. A lowercase lab marker can
        // never match a normalized (uppercase) admission code.
        var code=lab ? "lab:"+m.Id : Identity.Code();
        if (await db.Exec("""
            INSERT INTO rooms(id,owner_id,code,state,lab)
            SELECT $1,$2,$3,$4::jsonb,$6 WHERE
              (SELECT count(*) FROM rooms WHERE owner_id=$2 AND lab=$6 AND state->>'phase'<>'finished') < $5
            """,m.Id,m.OwnerId,code,JsonSerializer.Serialize(m,Db.Json),quota,lab) != 1)
            throw new Fault(429,lab ? "Limite di simulazioni aperte raggiunto. Termina o elimina un collaudo dalla regia."
                : "Limite di partite aperte raggiunto.");
        await db.Exec("INSERT INTO participants VALUES($1,$2)",m.Id,m.OwnerId);
    }

    internal async Task<JsonObject> Create(RoomName body, Actor actor)
    {
        var m = NewRoom(body.Name,actor);
        await using (var db = await pool.OpenConnectionAsync())
        {
            await using var tx = await db.BeginTransactionAsync();
            await InsertRoom(db,m,false);
            await tx.CommitAsync();
        }
        return await View(m.Id,actor);
    }

    internal async Task<JsonObject> Enter(PairCode body, Actor actor)
    {
        string id;
        await using (var db = await pool.OpenConnectionAsync())
        {
            await using var tx = await db.BeginTransactionAsync();
            id = await Identity.Admit(db,body.Code,actor.Name,actor.Id);
            await db.Exec("INSERT INTO participants VALUES($1,$2) ON CONFLICT DO NOTHING",id,actor.Id);
            await tx.CommitAsync();
        }
        return await View(id,actor);
    }

    internal async Task<object> List(Actor actor)
    {
        await using var db = await pool.OpenConnectionAsync();
        return await db.Rows("""
            SELECT id,state->>'name',state->>'phase',(state->>'revision')::bigint,owner_id,lab
            FROM rooms JOIN participants ON id=room_id WHERE user_id=$1 ORDER BY updated DESC
            """, r=>new {id=r.GetString(0),name=r.GetString(1),phase=r.GetString(2),
                revision=r.GetInt64(3),ownerId=r.GetString(4),lab=r.GetBoolean(5)},actor.Id);
    }

    internal async Task DeleteRoom(string id,long revision,Actor actor)
    {
        if (actor.Role!="user") throw Fault.Denied();
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        // Serialize deletion with moves, admission, clocks and audio acknowledgements.
        var m=await Load(db,id,true);
        if (m.OwnerId!=actor.Id) throw Fault.Denied();
        if (m.Revision!=revision) throw Fault.Stale();
        if (m.Phase is not ("lobby" or "suspended" or "finished" or "roundEnd"))
            throw new Fault(409,"Sospendi o termina la partita prima di eliminarla.");
        await RequireReleased(db,id);
        await db.Exec("DELETE FROM rooms WHERE id=$1 AND owner_id=$2",id,actor.Id);
        await tx.CommitAsync();
        try { await hub.Clients.Group(id).SendAsync("Changed",m.Revision+1); }
        catch (Exception ex) { logger.LogWarning(ex,"Notifica cancellazione non recapitata."); }
    }

    private static void CheckId(string? key)
    {
        if (key is not {Length: >= 8 and <= 80} ||
            key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not ':' and not '.'))
            throw Fault.Invalid("Identificativo comando non valido.");
    }

    internal async Task Move(string id, Actor actor, JsonElement body, CancellationToken ct, string? labSeat=null)
    {
        var owner=actor;
        if (labSeat!=null)
        {
            // Never run preparation or check permissions as the owner on a seat route.
            await using var read=await pool.OpenConnectionAsync(ct);
            actor=await ResolveSeat(read,id,labSeat,owner);
            if (actor.Role=="tv") throw Fault.Denied();
        }
        var info = body.Deserialize<RequestInfo>(Db.Json) ?? throw Fault.Invalid("Richiesta mancante.");
        var move = body.Deserialize<Move>(Db.Json)!;
        CheckId(info.RequestId);
        if (info.Revision is null || move.Type is null || move.Game is null || move.TeamId is null ||
            move.Value is null || move.MemberId is null || move.Rules is null ||
            move.Rules.Any(r=>r?.Content == null || r.Phase == null || r.Audience == null))
            throw Fault.Invalid("Comando incompleto.");
        var command=move.Type;
        if(command=="repeat")
        {
            await using var read=await pool.OpenConnectionAsync(ct);
            await Identity.RequireOwner(read,id,actor);
            if(await IsDuplicate(read,id,actor.Id,info.RequestId)) return;
            var prior=await Load(read,id,false);
            if(prior.Revision!=info.Revision) throw Fault.Stale();
            if(!Engine.View(prior,actor.Id,DateTimeOffset.UtcNow).Actions.Contains(command)) throw Fault.Denied();
            if(prior.Board==null)
            {
                var settings=(await ReadDeck(read,prior)).Repeat ??
                    throw Fault.Invalid("Questa prova è precedente all’aggiornamento. Avviane una nuova dalla regia.");
                info=settings with {RequestId=info.RequestId,Revision=info.Revision};
                move=new Move {Type="start",Game=prior.Game};
            }
            else
            {
                info=new(info.RequestId,info.Revision,false,null,null,null);
                move=new Move {Type=command};
            }
        }
        // Only the owner may launch real Echo audio from a simulation.
        if (ChangesRoster(move.Type) || move.Type=="start" && move.Game=="music" ||
            move.Type=="board" && move.Board?.Weights?.ContainsKey("music")==true)
        {
            await using var read=await pool.OpenConnectionAsync(ct);
            if(labSeat!=null) throw Fault.Denied();
            if(await read.Scalar("SELECT id FROM rooms WHERE id=$1 AND lab",id)!=null)
            {
                if(ChangesRoster(move.Type) || !info.LabMusicConsent) throw Fault.Denied();
                await Identity.RequireOwner(read,id,actor);
            }
        }
        var morph=move.Type=="start" && move.Game=="morph";
        if(morph || move.Type=="board" && move.Board?.Weights?.ContainsKey("morph")==true)
        {
            if(!string.IsNullOrEmpty(info.CardId) || body.EnumerateObject().Any(p=>
                p.Name.ToLowerInvariant() is "maskid" or "morphimports" or "portraits" or "portraitconsent"))
                throw Fault.Invalid("Il Morphing usa le foto dei personaggi approvati. Aggiorna la regia.");
        }
        GameSource source=new();
        if(move.Type=="start")
        {
            source=ValidateSource(move.Game,Selection(info,move.Game));
            info=info with {Generate=source.Mode=="ai"};
            if(info.Generate && (info.SongClues || info.SongArchive))
                throw Fault.Invalid("Seleziona una sola fonte compatibile con la prova.");
        }
        if (move.Type=="start" && move.Game=="sketch" && (info.Generate || !string.IsNullOrEmpty(info.CardId)))
            throw Fault.Invalid("Indovina cosa disegno usa solo l’archivio dei disegni approvati.");
        if(source.Category.Length>0 && !string.IsNullOrEmpty(info.CardId)) throw Fault.Invalid("Seleziona una categoria oppure una carta specifica.");
        if (info.PersonArchive && (move.Type!="start" || move.Game!="person" || info.Generate || !string.IsNullOrEmpty(info.CardId)))
            throw Fault.Invalid("Seleziona l’archivio personaggi soltanto per Indovina chi sono.");
        if(move.Type=="start" && move.Game=="songClues") info=info with {SongClues=true};
        info=ValidateSongSource(info,move);
        var audio=move.Type=="start" && move.Game=="music" ||
            move.Type=="board" && move.Board?.Weights?.ContainsKey("music")==true;
        var generatedSong=audio && Selection(info,"music").Mode=="ai" && !info.SongArchive;
        if (audio && (!info.MusicConsent || !info.EchoSong || (!generatedSong && !info.SongArchive)
                || string.IsNullOrWhiteSpace(info.PlayerId)) || !audio && info.EchoSong)
            throw Fault.Invalid("Scegli archivio o ChatGPT e autorizza la riproduzione su Echo.");
        if (info.Generate && !string.IsNullOrEmpty(info.CardId))
            throw Fault.Invalid("Seleziona una sola sorgente per la carta.");
        Card? card = null;
        Preparation? prepared = null;
        Sequence? sequence=null;
        Cast? cast=null;
        // Never hold the room lock during inference. Recheck revision and permissions at commit.
        if (move.Type=="start" && (info.Generate || morph))
        {
            if(info.Generate) RequireSubscription(move.Game,info.Provider);
            PartyProfile profile;
            Match before;
            string instructions;
            List<MusicChoice> choices=[];
            await using (var read = await pool.OpenConnectionAsync(ct))
            {
                await Identity.RequireOwner(read,id,actor);
                before = await Load(read,id,false);
                if (before.Revision != info.Revision)
                {
                    if (await IsDuplicate(read,id,actor.Id,info.RequestId)) return;
                    throw Fault.Stale();
                }
                if (!Engine.View(before,actor.Id,DateTimeOffset.UtcNow).Actions.Contains(command))
                    throw Fault.Denied();
                if (await IsDuplicate(read,id,actor.Id,info.RequestId)) return;
                if (move.Policies!=null)
                {
                    try { Engine.ValidatePolicies(move.Policies); }
                    catch (InvalidOperationException ex) { throw Fault.Invalid(ex.Message); }
                }
                await RequireReleased(read,id);
                var settings = await ReadSettings(read,actor.Id);
                profile = Resolve(info.Profile,info.Topic,info.Difficulty,(await ReadDeck(read,before)).Profile);
                profile=ApplyGuide(profile,source);
                instructions=info.Generate ? Instructions(settings,move.Game,source) : "";
                if (morph)
                {
                    if(move.Seconds==0) move.Seconds=move.Trials?.GetValueOrDefault("morph")?.Seconds ?? Engine.TrialSeconds(before,"morph");
                    cast=await Shortlist(read,actor,before,move,info,profile);
                }
                else if (move.Game=="music")
                {
                    if (!info.MusicConsent) throw Fault.Invalid("Autorizza l’invio dei metadati dei brani a ChatGPT.");
                    choices = await EchoHistory(read,before,info.PlayerId ?? "");
                }
            }
            if (cast!=null)
                (prepared,sequence)=await PreparePortrait(cast,profile,move.Seconds,ct);
            else prepared = await Prepare(actor,before,move.Game,profile,instructions,choices,ct,info.EchoSong);
            card = prepared.Card;
        }
        using var admission=sequence;
        await using var db = await pool.OpenConnectionAsync(ct);
        await Identity.Access(db,actor,id);
        await using var tx = await db.BeginTransactionAsync(ct);
        var m = await Load(db,id,true);
        // A logout may have removed the guest while this command waited for the room lock.
        if (labSeat!=null) actor=await ResolveSeat(db,id,labSeat,owner);
        else await VerifyGuest(db,id,actor);
        if (await IsDuplicate(db,id,actor.Id,info.RequestId)) return;
        var now = DateTimeOffset.UtcNow;
        if (await Advance(db,m,now) && !(move.Type=="buzz" && m.Phase=="playing" && m.Revision==info.Revision))
        {
            await Commit(db,tx,m,"system","tick",Identity.Id());
            throw Fault.Stale();
        }
        // A stroke in flight must not invalidate the captain's call. Parallel
        // votes also commute within the same window, never across proposals.
        var sameWindow = move.Window == m.Window && m.Window.Length>0 && info.Revision>=0 && info.Revision<=m.Revision;
        var simultaneous = sameWindow && ((move.Type=="submit" && m.Phase=="playing" && Engine.IsSimultaneousGame(m.Game))
            || (move.Type is "confirmReady" or "beginTeam" && m.Phase=="boardReady")
            || m.Game=="draw" && (move.Type=="answered" && m.Phase=="playing"
                || move.Type is "accept" or "reject" && m.Phase=="verdict"));
        if (m.Revision != info.Revision && !simultaneous) throw Fault.Stale();
        if (move.Type=="submit" && Engine.IsSimultaneousGame(m.Game) && !simultaneous) throw Fault.Stale();
        var view = Engine.View(m,actor.Id,now);
        if (!view.Actions.Contains(command) &&
            !(view.TeamActions.TryGetValue(move.TeamId,out var delegated) && delegated.Contains(command)))
            throw Fault.Denied();
        if (command=="addPlayer")
        {
            if (actor.Id!=m.OwnerId && move.TeamId!=view.TeamId) throw Fault.Denied();
            move.Value=Identity.GuestName(move.Value);
            await Identity.CheckRoster(db,id,move.Value);
        }
        else if (command=="availability" && actor.Id!=m.OwnerId &&
            !m.Members.Any(p=>p.Id==move.MemberId && p.TeamId==view.TeamId)) throw Fault.Denied();
        else if (command=="join" && !m.Members.Any(p=>p.Id==actor.Id))
            await Identity.CheckRoster(db,id,actor.Name,actor.Id);
        if (move.Type=="buzz" && m.ControlMode!="organizer" && await db.Scalar("""
            SELECT d.team_id FROM devices d LEFT JOIN controllers c ON d.controller_id=c.id
            WHERE d.room_id=$1 AND d.team_id=$2 AND d.expires>now()
              AND (d.controller_id IS NULL OR c.last_seen > clock_timestamp()-interval '25 seconds')
            """,id,view.TeamId) != null)
            throw Fault.Denied();
        if (move.Type=="start")
        {
            await RequireReleased(db,m.Id);
            var names=source.Decks??[];
            var priorDeck=await ReadDeck(db,m);
            var general=Resolve(info.Profile,info.Topic,info.Difficulty,priorDeck.Profile);
            var deck=new RoundDeck(general,prepared?.Deck.Result ??
                (string.IsNullOrEmpty(info.CardId) ? ArchiveSource()
                    : new("manual","Carta scelta dalla regia.","",false)),names);
            var profile=ApplyGuide(general,source);
            var fallback=move.Game=="sketch" ? info.SketchFilter?.Difficulty ?? 0 : general.Difficulty;
            var preference=SourceDifficulty.Archive(source.Difficulty,fallback);
            if(source.Mode=="deck") source=source with {Difficulty=preference};
            var preferences=priorDeck.Preferences ?? new();
            preferences[move.Game]=source with { SongArchive=move.Game=="music" && info.SongArchive };
            deck=deck with {WordDifficulty=move.Game=="words"?preference:null,Preferences=preferences};
            if (move.Game=="sketch")
            {
                card=await PickSketch(db,m,info.SketchFilter,1,names,preference);
                deck=deck with {Result=SketchSource()};
            }
            else if (info.SongClues || info.SongArchive)
            {
                card=await PickSong(db,m,profile,move.Game,info.PlayerId ?? "",info.EchoSong,move.Seconds,info.MusicConsent,names,preference)
                    ?? throw Fault.Invalid("Nessuna canzone disponibile.");
                deck=deck with {Result=SongSource()};
            }
            else if (move.Game=="music")
            {
                if (!string.IsNullOrEmpty(info.CardId))
                    throw Fault.Invalid("Scegli un telecomando Echo.");
                card = await Acquire(db,m,info.PlayerId ?? "",move.Seconds,false,card);
            }
            else if (info.CardId is {Length: > 0})
            {
                var raw = await db.Scalar("""
                    SELECT data::text FROM cards WHERE id=$1 AND owner_id=$2 AND active AND data->>'game'=$4
                      AND (cardinality($3::text[])=0 OR coalesce(nullif(deck,''),'Carte importate')=ANY($3)) FOR UPDATE
                    """,info.CardId,actor.Id,names,move.Game) ?? throw Fault.Denied();
                card = JsonSerializer.Deserialize<Card>(raw,Db.Json);
                if(names.Length==0 && move.Game!="words")
                {
                    var origin=await db.Scalar("SELECT coalesce(nullif(deck,''),'Carte importate') FROM cards WHERE id=$1",info.CardId);
                    if(origin!=null) names=[origin];
                }
            }
            else if(card==null && !info.Generate)
                card=await DrawCard(db,m,move.Game,profile,names,1,info.PersonArchive,preference,source.Category);
            if(card==null) throw Fault.Invalid($"{GameName(move.Game)} · Nessuna carta disponibile nei mazzi scelti. Prepara altre carte.");
            if(Engine.IsPublicGame(move.Game))
                deck=deck with {Repeat=RepeatSettings(info,move.Game,source,general,names)};
            await SaveDeck(db,m.Id,deck);
            await db.Exec("DELETE FROM portrait_frames WHERE room_id=$1",id);
            if (sequence!=null)
            {
                await StoreSequence(db,id,sequence,card,names,ct);
                now=DateTimeOffset.UtcNow;
            }
        }
        else if (move.Type=="confirmReady" && m.Phase=="manualReady" && m.Game=="music")
        {
            await Acquire(db,m,m.MusicPlayer,0,true);
            now=DateTimeOffset.UtcNow;
        }
        else if (move.Type=="restore" && !Engine.BetweenTurns(m.SuspendedPhase) && m.Game=="music" && m.SuspendedPhase!="roundEnd")
        {
            await RequireReleased(db,m.Id);
            await Acquire(db,m,m.MusicPlayer,0,true);
        }
        else if (m.Game=="words" && Engine.HasWordTime(m,now) && (move.Type is "pass" or "accept" || move.Type=="propose" && move.Value=="correct" && m.ActiveTrial?.Confirm==false)) card = await NextWord(db,m);
        if(command=="repeat" && m.Board!=null) await RequireReleased(db,m.Id);
        move.Type=command;
        var previous=m.Card?.Id;
        try { Engine.Apply(m,actor.Id,actor.Name,move,now,card); }
        catch (InvalidOperationException ex) { throw Fault.Invalid(ex.Message); }
        if(card!=null && m.Card?.Id==card.Id && previous!=card.Id)
        {
            await RecordPlay(db,card);
            if(move.Type!="start" && card.Game=="words")
            {
                var deck=await ReadDeck(db,m);
                if(deck.Result?.SourceName!="archive") await SaveDeck(db,m.Id,deck with {Result=ArchiveSource()});
            }
        }
        if(command=="repeat" && m.Board!=null) await CheckRepeatCapacity(db,m);
        if(move.Type=="board") await BeginBoard(db,m,info);
        await Commit(db,tx,m,actor.Id,move.Type,info.RequestId);
    }

    private static async Task<bool> IsDuplicate(NpgsqlConnection db, string room, string actor, string key) =>
        await db.Scalar("SELECT kind FROM commands WHERE room_id=$1 AND actor=$2 AND request_id=$3",
            room,actor,key) != null;
}
