using System.Text.Json;

namespace MoscoGame.Core;

public static partial class Engine
{
    private const int MaxTeams = 12;
    public const int MaxMembers = 100;
    private const int MaxStrokes = 300;
    private const int MaxStrokePoints = 180;
    private static readonly GameModule[] Games =
        [new QuizModule(), new WordsModule(), new DrawModule(), new SketchModule(), new MorphModule(), new LipsModule(), new DiscoverModule(), new MusicModule(), new GuillotineModule(), new MimeModule(), new PersonModule(), new PersonModule("songClues"), new OrderModule()];

    public static Match Create(string id, string name, string ownerId)
    {
        Require(!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(ownerId) && ownerId != "tv", "Identità della partita non valida.");
        return new Match
        {
            Id = id, Name = BoundedText(name, 60, "Nome della partita"), OwnerId = ownerId,
            TurnMode = "team",
            Policies = new PublicPolicies
            {
                Defaults = new PublicPolicy { SkipWindows = 1, FinalSeconds = 10, ReadmitFinal = true }
            }
        };
    }

    public static void Apply(Match match, string actorId, string actorName, Move move, DateTimeOffset now, Card? card = null)
    {
        Tick(match, now);
        var teamId = match.Members.Find(candidate => candidate.Id == actorId)?.TeamId ?? "";
        if (!Actions(match, actorId).Contains(move.Type))
        {
            // The session remains the organizer's. Validate each action against
            // the selected team, never against a union of several teams' rights.
            Require(!string.IsNullOrEmpty(move.TeamId) && DelegatedActions(match,actorId).TryGetValue(move.TeamId,out var actions)
                && actions.Contains(move.Type), "Azione non disponibile in questa fase o per questo ruolo.");
            teamId=move.TeamId;
        }

        if (move.Type is "start" or "board" && move.StartCountdown!=0)
        {
            Require(move.StartCountdown is >=1 and <=10,"Conto alla rovescia non valido.");
            match.StartCountdown=move.StartCountdown;
        }

        switch (move.Type)
        {
            case "team": AddTeam(match, move.Value); break;
            case "addPlayer": AddPlayer(match,actorId,move); break;
            case "availability": SetAvailability(match,actorId,move,now); break;
            case "removePlayer":
                Require(match.Members.RemoveAll(p=>p.Id==move.MemberId && p.Offline)==1,
                    "Scegli un giocatore senza telefono.");
                break;
            case "controlMode":
                Require(move.Value is "officials" or "organizer", "Scegli chi comanda le prove.");
                if (match.ControlMode==move.Value) break;
                match.ControlMode=move.Value;
                foreach (var t in match.Teams)
                    t.OfficialId=move.Value=="organizer" ? "" :
                        match.Members.Find(p=>p.TeamId==t.Id && !p.Offline && !p.Absent)?.Id ?? "";
                break;
            case "turnMode":
                Require(move.Value is "auto" or "team", "Scegli chi gestisce i turni.");
                match.TurnMode=move.Value;
                if (move.Value=="team")
                    foreach (var member in match.Members) member.Absent=false;
                break;
            case "join": Join(match, actorId, actorName, move.TeamId); break;
            case "official": TransferOfficial(match, actorId, move); break;
            case "policies": ConfigurePolicies(match, ValidatePolicies(move.Policies)); break;
            case "board": ConfigureBoard(match,move,now); break;
            case "changeExecutor": ChangeExecutor(match,move.MemberId); break;
            case "forceReady": BeginCountdown(match,now,actorId); break;
            case "confirmReady": ConfirmReady(match,teamId,now); break;
            case "retryBoard": Retry(match,now); break;
            case "continueManual": ContinueManual(match,now); break;
            case "start": Start(match, move, now, card); break;
            case "skipSong": SkipSong(match,now); break;
            case "repeat": Repeat(match, now, card); break;
            case "finish": SetPhase(match, "finished", now); break;
            case "beginTeam": BeginTeam(match, move, now); break;
            case "answered":
                Propose(match, teamId, "correct", "", now);
                // A borrowed phone may be returned when the answer is called.
                // Rejecting the claim must not reopen that private card.
                match.PerformerKey = null;
                if(match.ActiveTrial?.Confirm==false) Accept(match,actorId,now,null);
                break;
            case "correctLast": CorrectLast(match,actorId,now); break;
            case "buzz": Buzz(match, teamId, now); break;
            case "submit":
                if (Module(match.Game) is SimultaneousModule simultaneous)
                {
                    Require(match.Window.Length > 0 && move.Window == match.Window, "Finestra di risposta scaduta.");
                    SubmitSimultaneous(match, simultaneous, teamId, move.Value, now);
                }
                else Submit(match, move.Value, now);
                break;
            case "propose":
                Propose(match, teamId, move.Value, move.Reason, now);
                if(match.Game=="words" && match.ActiveTrial?.Confirm==false && move.Value=="correct")
                    Accept(match,actorId,now,card);
                break;
            case "accept": Accept(match, actorId, now, card); break;
            case "pass": Pass(match, now, card); break;
            case "reject" when match.Game == "words": match.Proposal!.Contested = true; break;
            case "reject":
            case "withdraw":
                ResetAttempt(match);
                SetPhase(match, "playing", now);
                break;
            case "cancel": Cancel(match, teamId, move.Value); break;
            case "pause": Pause(match, teamId, now); break;
            case "yes": VoteOnConsultation(match, actorId, teamId, yes: true, now); break;
            case "no": VoteOnConsultation(match, actorId, teamId, yes: false, now); break;
            case "resume": Resume(match, teamId, now); break;
            case "suspend": Suspend(match, now); break;
            case "restore": Restore(match, now); break;
            case "stroke": AddStroke(match, move.Value); break;
            case "undo": match.Strokes.RemoveAt(match.Strokes.Count - 1); break;
            case "clear": match.Strokes.Clear(); break;
            case "visibility": ChangeVisibility(match, move); break;
        }
    }

    public static DateTimeOffset? FeedbackDue(Match match) =>
        match.Phase == "feedback" ? match.FeedbackUntil : null;

    public static bool Tick(Match match, DateTimeOffset now)
    {
        if (match.Phase=="manualCountdown" && match.ManualDue<=now)
        {
            match.ManualDue=null;
            SetPhase(match,"playing",now);
            return true;
        }
        if (ResolveLegacyAttempt(match, now)) return true;

        var advanced = false;
        if (match.Phase == "answering" && CurrentResponse(match, now) == 0)
        {
            match.TimedOut = true;
            var deadline = match.ClockStartedAt?.AddTicks(match.ResponseTicks) ?? now;
            ((ProgressiveModule)Module(match.Game)).Resolve(match, deadline);
            advanced = true;
        }

        if (FeedbackDue(match) is { } due && now >= due)
        {
            // A late scheduler wake-up must not grant free playing time. Music
            // stays paused until the player acknowledges the new resume command.
            ContinueRound(match, match.Game == "music" ? now : due);
            advanced = true;
        }

        if (match.Phase == "playing" && CurrentTotal(match, now) == 0)
        {
            if (Module(match.Game) is SimultaneousModule simultaneous) FinishSimultaneous(match, simultaneous, now);
            else Close(match, "timeout", now);
            return true;
        }

        if (UntilFinalTicks(match) is { } threshold && now >= match.ClockStartedAt!.Value.AddTicks(threshold))
        {
            EnterFinal(match);
            // Fence stale device requests without counting another failed attempt,
            // restarting the music or moving the countdown's anchor.
            RotateWindow(match);
            return true;
        }

        return advanced;
    }

    private static void ContinueRound(Match match, DateTimeOffset now)
    {
        match.ResumeTeamIds.Clear();
        match.WindowNumber++;
        ResetAttempt(match);
        SetPhase(match, "playing", now);
    }

    // Before automatic scoring, an answer could be waiting for a verdict or
    // already scored and waiting for everyone to resume. Never score it twice.
    private static bool ResolveLegacyAttempt(Match match, DateTimeOffset now)
    {
        // A stored written answer must not become an oral claim during an upgrade.
        if (match.Phase == "verdict" && IsOralClue(match) &&
            (match.Submission.Length > 0 || match.Proposal is not { Value: "correct" } claim || claim.TeamId != match.CurrentTeamId))
        {
            ResetAttempt(match);
            if (match.TotalTicks > 0) SetPhase(match, "playing", now);
            else Close(match, "timeout", now);
            return true;
        }

        if (match.Phase is not ("verdict" or "ready") || Module(match.Game) is not ProgressiveModule module)
            return false;
        if (match.Phase == "ready") ContinueRound(match, now);
        else
        {
            match.AnswerMatches = !match.TimedOut && module.Matches(match.Card!, match.Submission);
            module.Resolve(match, now);
        }
        return true;
    }

    public static bool CardAvailable(Match match, Card card) =>
        !match.UsedCardIds.Contains(card.Id) && !match.UsedCardKeys.Contains(CardKey(card));

    public static int TrialSeconds(Match match, string game) =>
        match.Timings.Find(t => t.Game == game)?.Seconds ?? Module(game).Seconds;

    private static GameModule Module(string key) => Games.FirstOrDefault(module => module.Key == key)
        ?? throw new InvalidOperationException("Seleziona un gioco valido.");

    public static bool IsSimultaneousGame(string key) => Games.Any(module => module.Key == key && module is SimultaneousModule);

    private static bool IsPublic(Match match) => match.Game.Length > 0 && Module(match.Game).Public;

    private static bool IsClosed(string phase) => phase is "roundEnd" or "finished";

    private static void AddTeam(Match match, string value)
    {
        Require(match.Teams.Count < MaxTeams, $"La partita può avere al massimo {MaxTeams} squadre.");
        var name = BoundedText(value, 40, "Nome della squadra");
        Require(!match.Teams.Any(team => string.Equals(team.Name, name, StringComparison.OrdinalIgnoreCase)),
            "Esiste già una squadra con questo nome.");
        match.Teams.Add(new Team { Id = Guid.NewGuid().ToString(), Name = name });
    }

    private static void AddPlayer(Match match, string actorId, Move move)
    {
        ManagedTeam(match,actorId,move.TeamId);
        Require(match.Members.Count < MaxMembers, "La partita è al completo.");
        var name = BoundedText(move.Value, 32, "Nome del giocatore").Normalize();
        Require(!match.Members.Any(m=>string.Equals(m.Name,name,StringComparison.OrdinalIgnoreCase)),
            "Nome già utilizzato in questa partita.");
        // Roster entries never identify an account, session or simulated seat.
        match.Members.Add(new Member { Id="offline-"+Guid.NewGuid().ToString("N"),
            Name=name, TeamId=move.TeamId, Offline=true });
    }

    private static void Join(Match match, string actorId, string actorName, string teamId)
    {
        var team = match.Teams.Find(candidate => candidate.Id == teamId);
        Require(team is not null, "La squadra non esiste.");
        var member = match.Members.Find(candidate => candidate.Id == actorId);
        if (member is null)
        {
            Require(match.Members.Count < MaxMembers, "La partita ha già raggiunto il numero massimo di partecipanti.");
            member = new Member { Id = actorId, Name = BoundedText(actorName, 64, "Nome del giocatore") };
            match.Members.Add(member);
        }

        if (member.TeamId == teamId)
        {
            return;
        }

        var previous = match.Teams.Find(candidate => candidate.Id == member.TeamId);
        member.TeamId = teamId;
        member.Absent = false;
        if (previous?.OfficialId == actorId)
        {
            previous.OfficialId = match.Members.FirstOrDefault(candidate => candidate.TeamId == previous.Id && !candidate.Offline && !candidate.Absent)?.Id ?? "";
        }

        if (team!.OfficialId.Length == 0 && match.ControlMode=="officials")
        {
            team.OfficialId = actorId;
        }
    }

    private static void TransferOfficial(Match match, string actorId, Move move)
    {
        var recipient = match.Members.Find(member => member.Id == move.MemberId)
            ?? throw new InvalidOperationException("Scegli un componente della squadra.");
        Require(!recipient.Offline && !recipient.Absent, "Scegli una persona presente con un telefono.");
        var team = match.Teams.First(candidate => candidate.Id == recipient.TeamId);
        Require(string.IsNullOrEmpty(move.TeamId) || team.Id == move.TeamId, "Il destinatario deve appartenere alla squadra selezionata.");
        Require(actorId == match.OwnerId || team.OfficialId == actorId, "Soltanto l'organizzatore o la console ufficiale possono effettuare questo trasferimento.");
        if (team.OfficialId == recipient.Id) return;
        var waiting=AwaitingStart(match.Phase);
        Require(waiting || match.Phase == "lobby" || IsClosed(match.Phase) || match.ExecutorId != recipient.Id,
            "L'esecutore conosce la soluzione e non può diventare il telefono ufficiale durante la prova.");
        Require(IsClosed(match.Phase) || match.DrawingMemberId != recipient.Id,
            "Il telefono usato come foglio non può diventare ufficiale durante la prova.");
        team.OfficialId = recipient.Id;
        if (!waiting) return;
        if (match.Phase=="boardReady" && match.Board is {} board)
        {
            board.ReadyTeamIds.Remove(team.Id);
            // A phone promoted to captain can no longer serve as a drawing sheet.
            if (team.Id==match.CurrentTeamId || board.Handoff?.Sheet==recipient.Id)
            {
                board.ReadyTeamIds.Remove(match.CurrentTeamId);
                board.Handoff=null;
            }
        }
        RotateWindow(match);
    }

    private static void Start(Match match, Move move, DateTimeOffset now, Card? suppliedCard)
    {
        Require(TeamsReady(match), "Verifica i partecipanti e i comandi delle squadre.");
        Require(move.Rounds is >= 0 and <= 20, "Scegli da 1 a 20 giri. Con 0 mantieni il valore attuale.");
        var first = match.Turn == 0 && match.Board == null && match.RoundOutcome != "songSkipped";
        Require(move.ScoreTarget >= 0 && (first || move.ScoreTarget == 0 || move.ScoreTarget == match.ScoreTarget),
            "Scegli il punteggio da raggiungere prima di iniziare la partita.");
        Require(move.Passes is null or (>= 0 and <= 10), "Sono consentiti da 0 a 10 salti per turno.");
        var module = Module(move.Game);
        var team = match.Teams[match.Turn % match.Teams.Count];
        Require(module.Public || HasPair(match,team.Id),
            "Per questa prova servono due persone presenti nella squadra di turno. Aggiorna la formazione.");
        var executor = ResolveExecutor(match, team, module, move.MemberId);
        SetTrials(match,move);
        var timing = ResolveTiming(match, move, module);
        var policies = move.Policies == null ? null : ValidatePolicies(move.Policies);
        var card = SelectCard(match, module, suppliedCard);
        Require(card is not null, "Il mazzo di questo gioco è esaurito. Seleziona un altro gioco o carica una carta.");

        if (first)
        {
            match.ScoreTarget = move.ScoreTarget;
            if (move.ScoreTarget > 0) match.Rounds = 0;
            else if (move.Rounds > 0) match.Rounds = move.Rounds;
        }

        match.Timings.RemoveAll(candidate => candidate.Game == module.Key);
        match.Timings.Add(timing);
        match.Turn++;
        match.LastError = null;
        match.Game = module.Key;
        match.CurrentTeamId = team.Id;
        match.ExecutorId = executor;
        if (match.Board==null && executor.Length>0) match.PerformerHistory.Add(executor);
        if (policies != null) ConfigurePolicies(match, policies);
        BeginPublicRound(match, module, move, timing.Seconds);
        match.RemainingPasses = module.Key == "words" ? timing.Passes : 0;
        match.InitialTotalTicks = TimeSpan.FromSeconds(timing.Seconds + (module.Key == "morph" ? match.FinalSeconds : 0)).Ticks;
        match.TotalTicks = match.InitialTotalTicks;
        match.ResponseSeconds = timing.ResponseSeconds;
        match.WindowNumber = module.Public ? 1 : 0;
        match.RoundOutcome = "";
        match.CardStartedTicks = null;
        match.CardSamples.Clear();
        match.SamplesRecorded = false;
        match.PausedPhase = "";
        match.ResumeTeamIds.Clear();
        match.PauseResumeTeamIds.Clear();
        match.LastCard = null;
        match.Strokes.Clear();
        match.DrawingMemberId = "";
        match.PerformerKey = null;
        match.ActivityVisibility = ConfiguredVisibility(match, module);
        ResetAttempt(match);
        match.OrderOptions.Clear();
        match.SimultaneousAnswers.Clear();
        AssignCard(match, card!);
        if (module is SimultaneousModule simultaneous) simultaneous.Prepare(match);
        SetPhase(match, !module.Public ? "teamReady" :
            match.Board==null && match.StartCountdown>0 ? "manualReady" : "playing", now);
    }

    private static void BeginTeam(Match match, Move move, DateTimeOffset now)
    {
        var handoff = new Handoff(move.Value,move.MemberId,move.PerformerKey);
        ValidateHandoff(match,handoff);
        if (match.Phase=="boardReady")
        {
            match.Board!.Handoff=handoff;
            ConfirmReady(match,match.CurrentTeamId,now);
            return;
        }
        ApplyHandoff(match,handoff);
        if (match.Board==null && match.StartCountdown>0) BeginManualCountdown(match,now);
        else SetPhase(match, "playing", now);
    }

    private static void BeginManualCountdown(Match match, DateTimeOffset now)
    {
        match.ManualDue=now.AddSeconds(match.StartCountdown);
        SetPhase(match,"manualCountdown",now);
    }

    private static void ValidateHandoff(Match match, Handoff move)
    {
        Require(move.Support == "" || (match.Game == "draw" && move.Support is "paper" or "sheet"),
            "Scegli carta o foglio digitale solo per la prova di disegno.");
        var sheet = move.Support == "sheet";
        if(match.Game=="draw" && match.ActiveTrial is {Paper: not "choose"} rule)
            Require(rule.Paper==move.Support,"Usa il supporto scelto dalla regia.");
        if (sheet)
        {
            Require(!string.IsNullOrEmpty(move.Sheet) && match.Members.Any(m => m.Id == move.Sheet && !m.Offline && !m.Absent)
                && match.Teams.All(t => t.OfficialId != move.Sheet)
                && (match.ControlMode!="organizer" || move.Sheet!=match.OwnerId),
                "Scegli come foglio il telefono di un partecipante che non sia caposquadra.");
        }
        if (move.Key is {} key)
        {
            Require(key != Guid.Empty && Controller(match) == match.OwnerId, "Consegna del telefono non disponibile.");
        }
    }

    private static void ApplyHandoff(Match match,Handoff handoff)
    {
        match.PerformerKey=handoff.Key;
        match.DrawingMemberId=handoff.Support=="sheet" ? handoff.Sheet : "";
    }

    private static bool TeamsReady(Match m) => m.Teams.Count>=2 && m.Teams.All(team =>
        m.ControlMode=="organizer" ? m.TurnMode=="team" || m.Members.Any(p=>p.TeamId==team.Id && !p.Absent) : team.OfficialId.Length>0);

    // A name in the rotation and a handset for the secret need not coincide.
    private static string Controller(Match m)
    {
        if (m.Game.Length==0 || IsPublic(m)) return "";
        if (m.ExecutorId.Length>0 && m.Members.Any(p=>p.Id==m.ExecutorId && !p.Offline)) return m.ExecutorId;
        // An unassigned teammate must never acquire a live secret just by joining.
        if (m.ControlMode=="organizer") return m.OwnerId;
        return m.Teams.Find(t=>t.Id==m.CurrentTeamId)?.OfficialId ?? "";
    }

    private static string ResolveExecutor(Match match, Team team, GameModule module, string memberId)
    {
        if (module.Public) return "";
        if (match.TurnMode=="team")
        {
            Require(string.IsNullOrEmpty(memberId), "La squadra sceglie chi gioca.");
            return "";
        }
        var players=match.Members.Where(p=>p.TeamId==team.Id && !p.Absent).ToArray();
        if (!string.IsNullOrEmpty(memberId))
        {
            Require(players.Any(p=>p.Id==memberId), "Scegli una persona presente della squadra di turno.");
            return memberId;
        }
        Require(players.Length>0, "Aggiungi almeno una persona presente nella squadra di turno.");
        var history=match.Board?.History.Select(h=>h.ExecutorId).ToList() ?? match.PerformerHistory;
        // The captain plays just as often. Prefer a teammate only to break a tie
        // between players who have never performed.
        return players.OrderBy(p=>history.Count(id=>id==p.Id))
            .ThenBy(p=>history.LastIndexOf(p.Id)).ThenBy(p=>p.Id==team.OfficialId).First().Id;
    }

    private static GameTiming ResolveTiming(Match match, Move move, GameModule module)
    {
        var previous = match.Timings.Find(timing => timing.Game == module.Key);
        var seconds = move.Seconds == 0 ? previous?.Seconds ?? module.Seconds : move.Seconds;
        if (module.Key == "morph")
        {
            // Historical timings outside the supported range are not new input.
            if (move.Seconds == 0 && seconds is < 4 or > 60) seconds = module.Seconds;
            Require(seconds is >= 4 and <= 60, "Il morphing richiede da 4 a 60 secondi.");
        }
        if (module.Key is "person" or "songClues" or "sketch") Require(seconds is >= 10 and <= 180, "La rivelazione progressiva richiede da 10 a 180 secondi.");
        var responseSeconds = move.ResponseSeconds == 0 ? previous?.ResponseSeconds ?? module.ResponseSeconds : move.ResponseSeconds;
        Require(seconds is >= 1 and <= 600, "Il tempo della prova deve essere compreso tra 1 e 600 secondi.");
        Require(responseSeconds is >= 1 and <= 180, "Il tempo di risposta deve essere compreso tra 1 e 180 secondi.");
        return new GameTiming
        {
            Game = module.Key, Seconds = seconds, ResponseSeconds = responseSeconds,
            Passes = move.Passes ?? previous?.Passes ?? module.Passes,
        };
    }

    private static Card? SelectCard(Match match, GameModule module, Card? card)
    {
        // The API supplies the selected card. An empty source never switches decks.
        if (card is null) return null;

        Require(card.Game == module.Key && !string.IsNullOrWhiteSpace(card.Id) && card.Id.Length <= 128,
            "La carta selezionata non appartiene a questo gioco.");
        Require(card.Prompt is { Length: <= 1200 } && card.Answer is { Length: <= 300 } && !string.IsNullOrWhiteSpace(card.Answer)
            && card.Explanation != null && card.Explanation.Length <= (card.Game=="morph" ? 1300 : 1200) && card.Variants is { Count: <= 30 }
            && card.Variants.All(variant => variant is { Length: > 0 and <= 300 }), "La carta contiene testo mancante o troppo lungo.");
        Require(CardAvailable(match, card), "Questa carta è già stata usata nella partita.");
        Require(card.Forbidden is { Count: <= 20 } && card.Forbidden.All(word => word is { Length: > 0 and <= 100 }), "L'elenco delle parole vietate non è valido.");
        Require(card.Frames is { Count: <= 60 }, "La sequenza di fotogrammi non è valida.");
        if (module.Key=="sketch") Sketch.Validate(card.Ink);
        if (module.Key == "morph")
        {
            Require(card.Frames.Count >= 4 && card.Frames.All(IsPortraitFrame),
                "Il Morphing richiede una sequenza preparata con la foto di un personaggio approvato.");
        }
        else if (module.Key == "quiz")
        {
            Require(!string.IsNullOrWhiteSpace(card.Prompt), "La carta deve contenere una domanda.");
        }
        else if (module.Key == "lips")
        {
            Require(PuzzleFormat.IsValidLips(card.Answer), "Inserisci una breve frase da leggere sulle labbra.");
        }
        else if (module.Key == "discover")
        {
            Require(PuzzleFormat.IsValidDiscover(card.Prompt, card.Answer) && card.Variants.Count == 0,
                "Per Scova la parola servono un indizio e una frase senza varianti.");
        }
        else if (module.Key == "music")
        {
            Require(!string.IsNullOrWhiteSpace(card.Explanation) && card.Forbidden.Count == 0,
                "Per la prova musicale occorrono titolo e artista.");
        }

        Require(module.Key == "morph" || card.Frames.Count == 0, "Solo il Morphing usa fotogrammi.");
        PartyGameRules.Validate(card);
        return card;
    }

    // A title guessed from clues must not be replayed as audio in this match.
    public static string CardKey(Card card) => card.Game is "music" or "songClues" || card.Game=="person" && card.SongFacts!=null
        ? $"music:{AnswerMatching.Normalize(card.Answer)}:{AnswerMatching.Normalize(card.Explanation)}"
        : $"{card.Game}:{AnswerMatching.Normalize((card.Game == "quiz" ? card.Prompt : card.Game == "order" ? PartyGameRules.OrderKey(card) : card.Answer) ?? "")}";

    // The API resolves the single visible key against this room's rendered sequence.
    private static bool IsPortraitFrame(string? frame) => frame is { Length: 41 }
        && frame.StartsWith("portrait:", StringComparison.Ordinal)
        && frame.AsSpan(9).IndexOfAnyExcept("0123456789abcdef") < 0;

    private static void AssignCard(Match match, Card card)
    {
        match.Card = new Card
        {
            Id = card.Id, Game = card.Game, Prompt = card.Game == "music" ? "Ascolta il brano" : card.Prompt,
            Answer = card.Answer, Explanation = card.Explanation, SongFacts = card.SongFacts?.ToArray(),
            ArchiveSongId = card.SongFacts == null ? null : card.ArchiveSongId,
            Ink = card.Game=="sketch" ? card.Ink!.Select(line=>line.ToArray()).ToArray() : null,
            Forbidden = [.. card.Forbidden], Frames = [.. card.Frames], Variants = [.. card.Variants], Items = [.. card.Items],
        };
        match.UsedCardIds.Add(card.Id);
        match.UsedCardKeys.Add(CardKey(card));
    }

    private static void Pass(Match match, DateTimeOffset now, Card? nextCard)
    {
        if (!HasWordTime(match,now)) { Close(match,"timeout",now); return; }
        var selected = SelectNextWord(match, nextCard);
        match.RemainingPasses--;
        NextWord(match, now, selected);
    }

    internal static Card? SelectNextWord(Match match, Card? nextCard) =>
        SelectCard(match, Module("words"), nextCard);

    internal static void NextWord(Match match, DateTimeOffset now, Card? selected)
    {
        if (selected is null)
        {
            Close(match, "deckExhausted", now);
            return;
        }

        Sample(match, match.Proposal?.Value ?? "skipped", now);
        match.LastCard = match.Card;
        AssignCard(match, selected);
        ResetAttempt(match);
        SetPhase(match, "playing", now);
    }

    private static void CorrectLast(Match match,string actorId,DateTimeOffset now)
    {
        var attempt=match.LastError!;
        match.AnswerTeamId=attempt.TeamId;
        match.WindowNumber=attempt.WindowNumber;
        match.AnswerMatches=true;
        if (attempt.PenaltyId is {} id)
        {
            var penalty=match.Moves.Single(m=>m.Id==id && m.Turn==match.Turn && m.TeamId==attempt.TeamId);
            AddScore(match,attempt.TeamId,-penalty.Amount,"Penalità restituita",actorId,false,id);
        }
        AddScore(match,attempt.TeamId,attempt.Points,"Corretta dalla regia",actorId,true);
        Close(match,"correct",now);
    }

    private static void Buzz(Match match, string teamId, DateTimeOffset now)
    {
        match.LastError=null;
        match.AnswerTeamId = teamId;
        match.ResponseTicks = TimeSpan.FromSeconds(match.ResponseSeconds).Ticks;
        SetPhase(match, "answering", now);
    }

    private static bool IsOralClue(Match match) => match.Game is "draw" or "mime" or "lips";

    private static void Submit(Match match, string value, DateTimeOffset now)
    {
        if (Module(match.Game) is not ProgressiveModule module)
            throw new InvalidOperationException("Questa prova si gioca a voce.");
        var submission = BoundedText(value, 300, "Risposta", allowEmpty: true);
        Require(submission.Any(char.IsLetterOrDigit), "Scrivi una risposta contenente almeno una lettera o una cifra.");
        match.Submission = submission;
        match.AnswerMatches = module.Matches(match.Card!, submission);
        module.Resolve(match, now);
    }

    private static void Propose(Match match, string teamId, string value, string reason, DateTimeOffset now)
    {
        Require(value is "correct" or "wrong", "Indica se la prova è riuscita oppure no.");
        if (match.Game == "words")
        {
            Require((teamId == match.CurrentTeamId) == (value == "correct"),
                "Solo l’esecutore può dichiarare il successo e solo un’avversaria può segnalare un errore.");
            reason = "";
        }
        Require(value != "correct" || Module(match.Game).CanCredit(match),
            "La prova non consente di assegnare punti in questa fase.");
        var text = BoundedText(reason, 300, "Motivo dell'esito", allowEmpty: true);
        match.Proposal = new Proposal
        {
            Version = ++match.ProposalVersion,
            TeamId = teamId,
            SubjectTeamId = SubjectTeamId(match),
            Value = value,
            Reason = text,
        };
        if (match.Phase != "verdict")
        {
            SetPhase(match, "verdict", now);
        }
    }

    private static void Accept(Match match, string actorId, DateTimeOffset now, Card? nextCard)
    {
        var proposal = match.Proposal!;
        Require(proposal.Value != "correct" || Module(match.Game).CanCredit(match),
            "Non si possono assegnare punti senza una risposta valida.");
        Module(match.Game).Accept(match, proposal, actorId, now, nextCard);
        proposal.AcceptedBy = actorId;
    }

    private static string SubjectTeamId(Match match) => match.AnswerTeamId.Length > 0 ? match.AnswerTeamId : match.CurrentTeamId;

    private static void ResetAttempt(Match match)
    {
        match.AnswerTeamId = "";
        match.Submission = "";
        match.AnswerMatches = null;
        match.TimedOut = false;
        match.Proposal = null;
        match.ResponseTicks = 0;
    }

    internal static void AddScore(Match match, string teamId, int amount, string reason, string actorId, bool isResult, string reverses = "")
    {
        var move = new ScoreMove
        {
            Id = Guid.NewGuid().ToString(), TeamId = teamId, Game = match.Game, Turn = match.Turn,
            Amount = amount, Reason = reason, ActorId = actorId, IsResult = isResult, Reverses = reverses,
            WindowNumber = match.WindowNumber, ProposalVersion = isResult ? match.Proposal?.Version : null,
        };
        match.Teams.First(team => team.Id == teamId).Score += amount;
        match.Moves.Add(move);
    }

    // Only evaluate after a whole trial, including all words, simultaneous answers,
    // penalties and reversals. Reaching the target mid-turn never stops play.
    public static bool GoalReached(Match match) => match.ScoreTarget > 0
        ? match.Teams.Any(team => team.Score >= match.ScoreTarget)
        : match.Turn >= match.Rounds * match.Teams.Count;

    internal static void Close(Match match, string outcome, DateTimeOffset now)
    {
        match.LastError = null;
        Sample(match, outcome is "deckExhausted" or "timeLimit" ? match.Proposal?.Value ?? "skipped" : outcome, now);
        match.RoundOutcome = outcome;
        match.PerformerKey = null;
        if (match.Board is {} board) board.Due=now.AddSeconds(board.Options.Interval);
        match.ResumeTeamIds.Clear();
        match.PauseResumeTeamIds.Clear();
        match.PauseVote = null;
        match.PausedPhase = "";
        // Even at the last deadline a pending cancellation must be decided by the teams.
        var phase = match.CancelVote is null && GoalReached(match)
            ? "finished" : "roundEnd";
        SetPhase(match, phase, now);
    }

    private static void AddStroke(Match match, string value)
    {
        Require(match.Strokes.Count < MaxStrokes, "La lavagna è piena. Annulla un tratto oppure cancella il disegno.");
        Require(value is { Length: > 0 and <= 16000 }, "Il tratto del disegno non è valido.");
        List<List<double>>? stroke;
        try
        {
            stroke = JsonSerializer.Deserialize<List<List<double>>>(value);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Il tratto del disegno non è valido.");
        }

        Require(stroke is { Count: >= 1 and <= MaxStrokePoints }
            && stroke.All(point => point is { Count: 2 } && point.All(coordinate => double.IsFinite(coordinate) && coordinate is >= 0 and <= 1)),
            "Le coordinate del disegno devono essere comprese tra 0 e 1.");
        match.Strokes.Add(stroke!);
    }

    internal static void SetPhase(Match match, string phase, DateTimeOffset now)
    {
        match.TotalTicks = CurrentTotal(match, now);
        match.ResponseTicks = CurrentResponse(match, now);
        if (match.Game == "music") phase = MusicModule.Barrier(match.Phase, phase);
        match.MusicPendingSince = phase is "musicStart" or "musicResume" or "musicPause" ? now : null;
        match.ClockStartedAt = phase is "playing" or "answering" ? now : null;
        match.FeedbackUntil = phase == "feedback" ? now.AddMilliseconds(1500) : null;
        if (phase=="finished" && match.RoundOutcome.Length>0 && match.Phase!="roundEnd")
            match.WinnersAt=now.AddSeconds(6);
        match.Phase = phase;
        if (UntilFinalTicks(match) == 0) EnterFinal(match);
        if (match.Turn > 0) RotateWindow(match);
    }

    private static void RotateWindow(Match match) => match.Window = $"{match.Turn:x}-{++match.WindowSequence:x}";

    private static long CurrentTotal(Match match, DateTimeOffset now) => Remaining(match.TotalTicks, match.Phase == "playing" ? match.ClockStartedAt : null, now);

    private static long CurrentResponse(Match match, DateTimeOffset now) => Remaining(match.ResponseTicks, match.Phase == "answering" ? match.ClockStartedAt : null, now);

    private static long Remaining(long ticks, DateTimeOffset? start, DateTimeOffset now) => start is null
        ? ticks : Math.Max(0, ticks - Math.Max(0, (now - start.Value).Ticks));

    private static int Milliseconds(long ticks) => (int)((ticks + TimeSpan.TicksPerMillisecond - 1) / TimeSpan.TicksPerMillisecond);

    private static string BoundedText(string? value, int limit, string label, bool allowEmpty = false)
    {
        var result = value?.Trim() ?? "";
        Require((allowEmpty || result.Length > 0) && result.Length <= limit && !result.Any(char.IsControl),
            $"{label}: massimo {limit} caratteri, senza caratteri di controllo.");
        return result;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
