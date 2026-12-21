namespace MoscoGame.Core;

public sealed record PerformerView(string Answer, string[] Forbidden);

public static partial class Engine
{
    public static RoomView View(Match match, string actorId, DateTimeOffset now)
    {
        var teamId = match.Members.Find(member => member.Id == actorId && !member.Offline)?.TeamId ?? "";
        var controller = Controller(match);
        var phase = VisiblePhase(match);
        var remainingTotal = CurrentTotal(match, now);
        // A host can end the match before confirming a manually selected card.
        var concealed = BetweenTurns(phase) || phase == "teamReady" ||
            match.Phase=="finished" && match.RoundOutcome.Length==0;
        var liveOwner = actorId == match.OwnerId && phase != "closed";
        var guessing = match.Game == "words" && phase != "closed" && teamId == match.CurrentTeamId
            && teamId.Length > 0 && actorId != controller && !(liveOwner && match.ControlMode=="organizer");
        var showSubmission = phase == "closed" && match.RoundOutcome == "correct" && IsPublic(match)
            && Allows(match, "submission", phase, actorId, teamId);
        var previousSolved = match.Game=="words" && match.LastCard is {} last
            && match.CardSamples.LastOrDefault() is { Outcome:"correct" } sample && sample.CardId==last.Id;
        var actions = Actions(match, actorId);
        var delegated = DelegatedActions(match, actorId);
        var resumeVotes = new List<string>();
        if (UnderlyingPhase(match) == "paused")
        {
            resumeVotes = match.PauseResumeTeamIds;
        }

        // Do not turn the last, unanswered draw into a public solution at expiry.
        var recap = match.Game=="words" && phase=="closed" && match.RoundOutcome=="timeout";
        var visibleCard = recap ? match.LastCard : match.Card;
        return new RoomView
        {
            CountdownMs = match.Phase=="manualCountdown" && match.ManualDue is {} anchor ? Milliseconds((anchor-now).Ticks) : null,
            RevealMs = match.Phase=="finished" && match.WinnersAt is {} reveal ? (int)Math.Clamp((reveal-now).TotalMilliseconds,-6000,6000) : null,
            PreviousBoardTurns = match.PreviousBoardTurns is {} history ? [..history] : null,
            Board = match.Board is {} b ? new BoardView(b.Options,[..b.History],
                b.Due is {} due && match.Phase!="suspended" && match.CancelVote==null && match.Phase!="finished"
                    ? (int)Math.Clamp((due-now).TotalMilliseconds,0,60000) : null,b.Notice,[..b.ReadyTeamIds]) : null,
            Id = match.Id, Name = match.Name, OwnerId = match.OwnerId, ViewerId = actorId,
            Trial = match.ActiveTrial,
            SongClues = match.Game=="songClues" || match.Game=="person" && (match.Board?.SongClues==true || match.Card?.SongFacts!=null),
            SongArchive = match.Game=="music" && (match.Board?.SongArchive==true || match.Card?.SongFacts!=null),
            MusicSubstituted = match.Game=="music" && match.Card?.MusicSubstituted==true &&
                match.RoundOutcome!="cancelled" && (liveOwner || phase=="closed"),
            Phase = match.Phase, Game = match.Game, Revision = match.Revision, TeamId = teamId,
            Teams = match.Teams.Select(CopyTeam).ToList(),
            ControlMode = match.ControlMode, TurnMode = match.TurnMode, ControllerId = controller, TeamActions = delegated,
            Members = match.Members.Select(CopyMember).ToList(),
            CurrentTeamId = match.CurrentTeamId, ExecutorId = match.ExecutorId, AnswerTeamId = match.AnswerTeamId,
            Window = match.Window, WindowNumber = match.WindowNumber,
            Policies = CopyPolicies(match.Policies), FinalPhase = match.FinalPhase, FinalSeconds = match.FinalSeconds,
            FrameCount = FrameCount(match), SkipRemaining = VisibleSkips(match),
            EligibleTeamIds = match.Phase == "playing" && IsPublic(match) && !IsSimultaneousGame(match.Game)
                ? match.Teams.Where(team => CanBuzz(match, team.Id)).Select(team => team.Id).ToList() : [],
            Simultaneous = IsSimultaneousGame(match.Game),
            HasSubmitted = teamId.Length > 0 && match.SimultaneousAnswers.ContainsKey(teamId),
            SubmittedCount = match.SimultaneousAnswers.Count,
            SimultaneousResults = IsClosed(match.Phase) && match.RoundOutcome != "cancelled" && IsSimultaneousGame(match.Game)
                ? ProjectSimultaneous(match, (SimultaneousModule)Module(match.Game)) : [],
            RemainingMs = Milliseconds(remainingTotal), ResponseRemainingMs = Milliseconds(CurrentResponse(match, now)),
            CorrectionTeamId = actions.Contains("correctLast") ? match.LastError!.TeamId : "",
            WordPasses = match.Trials.GetValueOrDefault("words")?.Passes ?? match.Board?.Options.WordPasses ?? match.Timings.Find(t => t.Game == "words")?.Passes
                ?? WordsModule.DefaultPasses,
            RemainingPasses = match.RemainingPasses, Turn = match.Turn, Rounds = match.Rounds, ScoreTarget = match.ScoreTarget,
            Round = match.Turn > 0 ? (match.Turn - 1) / match.Teams.Count + 1 : 0,
            Moves = match.Moves.Select(CopyScoreMove).ToList(),
            Winners = Winners(match), RoundOutcome = match.RoundOutcome, Actions = actions,
            CanProposeCorrect = match.Game=="words" && Module(match.Game).CanCredit(match)
                && (actorId==controller && actions.Contains("propose")
                    || delegated.GetValueOrDefault(match.CurrentTeamId)?.Contains("propose")==true),
            Card = concealed ? null : match.RoundOutcome=="cancelled" ? new CardView() : ProjectCard(match, visibleCard, phase, actorId, teamId, remainingTotal),
            LastCard = concealed || phase=="closed" || (!previousSolved && (liveOwner || guessing))
                ? null : ProjectCard(match, match.LastCard, "closed", actorId, teamId, remainingTotal),
            DrawingMemberId = concealed ? "" : match.DrawingMemberId,
            Strokes = !concealed && Allows(match, "drawing", phase, actorId, teamId)
                ? match.Strokes.Select(stroke => stroke.Select(point => point.ToList()).ToList()).ToList() : [],
            Submission = showSubmission ? match.Submission : "", AnswerMatches = showSubmission ? match.AnswerMatches : null,
            TimedOut = match.TimedOut,
            Proposal = !concealed && !guessing && match.Proposal is { } proposal ? CopyProposal(proposal, liveOwner) : null,
            PauseVote = match.Game == "music" && match.Phase != "pauseVote" ? null : CopyVote(match.PauseVote),
            CancelVote = CopyVote(match.CancelVote), ResumeTeamIds = [.. resumeVotes],
            VisibilityVersion = match.Turn > 0 ? match.ActivityVisibility.Version : 0,
            VisibilityProfiles = actorId == match.OwnerId ? Games.Select(module => ConfiguredVisibility(match, module)).ToList() : [],
        };
    }

    // Separate from View: the key is chosen at the handoff, lives only in
    // the performer's tab and is cleared on return or at the end of the turn.
    public static PerformerView? PerformerCard(Match match, string actorId, Guid key, string window, DateTimeOffset now)
    {
        if (actorId!=match.OwnerId || Controller(match)!=actorId || match.PerformerKey!=key ||
            key==Guid.Empty || match.Window!=window || match.Phase!="playing" ||
            CurrentTotal(match,now)<=0 || match.Card is not {} card) return null;
        return new(card.Answer,card.Game=="words" ? [..card.Forbidden] : []);
    }

    private static List<string> Actions(Match match, string actorId)
    {
        if (string.IsNullOrEmpty(actorId) || actorId == "tv")
        {
            return [];
        }

        var member = match.Members.Find(candidate => candidate.Id == actorId);
        if (member?.Offline==true) return [];
        var teamId = member?.TeamId ?? "";
        var owner = actorId == match.OwnerId;
        var official = match.Teams.Any(team => team.Id == teamId && team.OfficialId == actorId);
        return Actions(match, actorId, teamId, owner, official);
    }

    private static Dictionary<string,List<string>> DelegatedActions(Match match,string actorId)
    {
        if (match.ControlMode!="organizer" || actorId!=match.OwnerId || match.Phase=="lobby") return [];
        return match.Teams.ToDictionary(t=>t.Id,t=>Actions(match,actorId,t.Id,false,true,delegated:true));
    }

    private static List<string> Actions(Match match, string actorId, string teamId, bool owner, bool official, bool delegated=false)
    {
        if (match.Phase == "finished") return [];
        var skipSong = !delegated && match.Game=="music" && UnderlyingPhase(match)=="musicStart" &&
            (owner || official && teamId==match.CurrentTeamId);
        List<string> actions = skipSong ? ["skipSong"] : [];
        if (match.Phase == "suspended")
        {
            if (!delegated && match.Board?.TechnicalStop==true && official && match.Game!="music") return ["restore"];
            // Teams can abandon a broken audio activity unanimously without a
            // working provider. Preserve any interrupted pause vote for restore.
            if (match.Game != "music" || BetweenTurns(match.SuspendedPhase) || IsClosed(match.SuspendedPhase)) return owner ? ["restore"] : [];
            if (match.CancelVote is { } cancellation)
            {
                if (official && !cancellation.YesTeamIds.Contains(teamId)) actions.AddRange(["yes", "no"]);
                return actions;
            }
            if (owner) actions.Add("restore");
            if (official && teamId != SubjectTeamId(match)) actions.Add("cancel");
            return actions;
        }

        if (owner)
        {
            AddOwnerActions(match, actions);
        }
        if (match.Phase=="roundEnd" && match.RoundOutcome=="songSkipped") return actions;

        if (!delegated && (owner || official) && match.TurnMode=="auto" && match.Phase is not ("countdown" or "manualCountdown"))
        {
            if (match.Teams.Count>0 && match.Members.Count<MaxMembers) actions.Add("addPlayer");
            if (match.Members.Count>0) actions.Add("availability");
        }

        if (match.ControlMode=="officials" && (owner || official) && match.Members.Count>0
            && (!BetweenTurns(match.Phase) || AwaitingStart(match.Phase)))
            actions.Add("official");
        if (!delegated && match.Phase is "teamReady" or "boardReady" && match.ExecutorId.Length>0
            && (owner || official && teamId==match.CurrentTeamId)
            && match.Members.Any(p=>p.TeamId==match.CurrentTeamId && p.Id!=match.ExecutorId && !p.Absent))
            actions.Add("changeExecutor");
        if (match.Phase=="manualReady")
        {
            if (official && teamId==match.CurrentTeamId) actions.Add("confirmReady");
            if (owner) actions.Add("finish");
            return actions;
        }
        if (match.Phase=="manualCountdown") return actions;
        if (match.Phase == "teamReady")
        {
            if (!delegated && Controller(match) == actorId && HasPair(match,match.CurrentTeamId)) actions.Add("beginTeam");
            return actions;
        }
        if (BetweenTurns(match.Phase))
        {
            if (owner) actions.Add("finish");
            var handoff=match.Phase=="boardReady" && match.StartCountdown>0 && !IsPublic(match);
            if (handoff && match.Board!.Handoff==null && !delegated && actorId==Controller(match)) actions.Add("beginTeam");
            if (!delegated && match.Phase=="boardBlocked" && (owner || official)) actions.Add("retryBoard");
            if (owner && match.Phase=="boardBlocked" && match.Board!.Schedule.ElementAtOrDefault(match.Turn)=="music")
                actions.Add("continueManual");
            if (match.Phase=="boardReady" && owner && match.ControlMode=="officials" && match.Board!.ReadyTeamIds.Count>0
                && (match.StartCountdown==0 || match.Board.ReadyTeamIds.Contains(match.CurrentTeamId)))
                actions.Add("forceReady");
            if (match.Phase=="boardReady" && official && (!handoff || teamId!=match.CurrentTeamId) && !match.Board!.ReadyTeamIds.Contains(teamId)
                && (match.Board.Options.Confirmation!="executor" || teamId==match.CurrentTeamId))
                actions.Add("confirmReady");
            return actions;
        }
        if (match.Phase == "lobby")
        {
            actions.Add("join");
        }

        if (match.Game == "draw" && match.Phase == "playing" && match.DrawingMemberId == actorId && !official)
        {
            if (match.Strokes.Count < MaxStrokes) actions.Add("stroke");
            if (match.Strokes.Count > 0) actions.AddRange(["undo", "clear"]);
        }

        if (match.Phase is "playing" or "verdict" && !IsPublic(match))
        {
            var performer = delegated ? teamId == match.CurrentTeamId :
                match.ControlMode=="officials" && actorId==Controller(match);
            if (match.Game == "words") AddWordActions(match, performer, official, teamId, actions);
            else if (performer && match.Phase=="playing") actions.Add("answered");
            else if (official && teamId!=match.CurrentTeamId && match.Phase=="verdict" && match.Proposal!=null)
                actions.AddRange(["accept", "reject"]);
        }

        if (official)
        {
            AddTeamActions(match, teamId, actions);
        }

        return actions;
    }

    private static void AddWordActions(Match match, bool executor, bool official, string teamId, List<string> actions)
    {
        var opponent = official && teamId != match.CurrentTeamId;
        var proposal = match.Proposal;
        if (proposal is null)
        {
            if (executor || opponent) actions.Add("propose");
            if (executor && match.Phase == "playing" && match.RemainingPasses > 0) actions.Add("pass");
        }
        else if (proposal.TeamId == match.CurrentTeamId)
        {
            // An opponent may still flag a violation before confirming the point.
            if (opponent) actions.AddRange(["accept", "propose"]);
        }
        else if (proposal.Contested)
        {
            if (opponent && proposal.TeamId == teamId) actions.AddRange(["propose", "withdraw"]);
        }
        else if (executor)
        {
            actions.AddRange(["accept", "reject"]);
        }
    }

    private static void AddOwnerActions(Match match, List<string> actions)
    {
        if (match.LastError!=null && match.Phase is "feedback" or "playing" or "musicResume"
            && match.CancelVote==null && Module(match.Game) is ProgressiveModule)
            actions.Add("correctLast");
        if (CanRepeat(match)) actions.Add("repeat");
        if (!IsClosed(match.Phase) || match.Phase == "roundEnd")
        {
            actions.AddRange(["suspend", "visibility"]);
        }

        if (match.Phase == "lobby")
        {
            actions.AddRange(["finish","turnMode","controlMode"]);
            if (match.TurnMode=="team" && match.Teams.Count > 0 && match.Members.Count < MaxMembers) actions.Add("addPlayer");
            if (match.Members.Any(m=>m.Offline)) actions.Add("removePlayer");
            if (match.Teams.Count < MaxTeams)
            {
                actions.Add("team");
            }

            if (TeamsReady(match))
            {
                actions.AddRange(["start", "board", "policies"]);
            }
        }
        else if (match.Phase == "roundEnd" && match.CancelVote is null)
        {
            if(match.Board==null) actions.AddRange(["start", "policies"]);
            actions.Add("finish");
        }
    }

    private static void AddTeamActions(Match match, string teamId, List<string> actions)
    {
        // A pause cannot be rejected or scored while silence is unconfirmed.
        if (match.Phase == "musicPause" && match.PauseVote is not null) return;
        var subject = teamId == SubjectTeamId(match);
        if (match.Phase == "playing" && IsSimultaneousGame(match.Game))
        {
            if (!match.SimultaneousAnswers.ContainsKey(teamId)) actions.Add("submit");
        }
        else if (match.Phase == "playing" && IsPublic(match) && CanBuzz(match, teamId))
        {
            actions.Add("buzz");
        }
        else if (subject && match.Phase == "answering" && IsPublic(match))
        {
            actions.Add("submit");
        }

        var vote = match.PauseVote ?? match.CancelVote;
        if (vote is not null && !vote.YesTeamIds.Contains(teamId) && !vote.NoTeamIds.Contains(teamId))
        {
            actions.AddRange(["yes", "no"]);
        }
        else if (vote is null && match.Turn > 0)
        {
            if (match.Phase is "playing" or "answering" or "verdict" or "ready")
            {
                actions.Add("pause");
            }

            if (!subject && match.RoundOutcome != "cancelled")
            {
                actions.Add("cancel");
            }
        }

        if (match.Phase == "paused" && !match.PauseResumeTeamIds.Contains(teamId))
        {
            actions.Add("resume");
        }
    }

    private static bool CanBuzz(Match match, string teamId) =>
        match.Teams.Count < 2 || (teamId != match.SkippedTeamId && !match.SkipRemaining.ContainsKey(teamId));

    private static string UnderlyingPhase(Match match) => match.Phase == "suspended" ? match.SuspendedPhase : match.Phase;

    private static string VisiblePhase(Match match)
    {
        var phase = UnderlyingPhase(match);
        if (phase is "paused" or "pauseVote")
        {
            phase = match.PausedPhase;
        }

        return IsClosed(phase) ? "closed" : phase;
    }

    private static List<string> Winners(Match match)
    {
        if (match.Phase != "finished" || match.Turn == 0 || match.Teams.Count == 0)
        {
            return [];
        }

        var best = match.Teams.Max(team => team.Score);
        return match.Teams.Where(team => team.Score == best).Select(team => team.Id).ToList();
    }

    private static CardView? ProjectCard(Match match, Card? card, string phase, string actorId, string teamId, long totalTicks)
    {
        if (card is null)
        {
            return null;
        }

        bool Show(string content) => Allows(match, content, phase, actorId, teamId);
        var frameIndex = -1;
        var frame = "";
        if (match.Game == "morph" && card.Frames.Count > 0 && Show("frame"))
        {
            var elapsedSeconds = Math.Max(0, match.InitialTotalTicks - totalTicks) / TimeSpan.TicksPerSecond;
            var count = FrameCount(match);
            frameIndex = phase=="closed" && match.RoundOutcome=="correct" ? count-1
                : (int)Math.Min(count - 1, elapsedSeconds);
            // Keep the final portrait visible during extra time. Never forward inline
            // images from older room snapshots.
            var source = count > 1 ? frameIndex * (card.Frames.Count - 1) / (count - 1) : 0;
            if (IsPortraitFrame(card.Frames[source])) frame = card.Frames[source];
        }

        var answerVisible = Show("answer") && !(card.Game == "music" && match.RoundOutcome == "cancelled");
        var promptVisible = Show("prompt") && (IsPublic(match) || answerVisible);
        int duration = Math.Max(1,Milliseconds(match.InitialTotalTicks)*90/(match.ActiveTrial?.Pace ?? 100));
        return new CardView
        {
            Sketch = card.Game=="sketch" && card.Ink!=null && Show("drawing")
                ? Sketch.Project(card.Ink,duration,phase=="closed" ? duration :
                    Math.Clamp(Milliseconds(match.InitialTotalTicks-totalTicks),0,duration),match.Phase=="playing") : null,
            // A drawing or word prompt can itself be the secret.
            Prompt = promptVisible ? card.Prompt : "",
            Items = card.Game == "order" ? [.. match.OrderOptions] : !promptVisible ? [] : (card.Game is "person" or "songClues" || card.Game=="guillotine" && match.ActiveTrial?.Sequential==true) && phase != "closed"
                ? card.Items.Take(Clues(match,totalTicks)).ToList()
                : [.. card.Items],
            MaskedWords = card.Game == "discover" && promptVisible
                ? DiscoverModule.Board(card.Answer, match.Turn, match.InitialTotalTicks, RevealRemaining(match,totalTicks), answerVisible) : [],
            Answer = answerVisible ? card.Answer : "",
            Variants = answerVisible ? [.. card.Variants] : [],
            Explanation = answerVisible ? card.Explanation : "",
            SongFacts = answerVisible && phase=="closed" ? card.SongFacts?.ToArray() : null,
            Forbidden = phase!="closed" && Show("forbidden") ? [.. card.Forbidden] : [],
            Frame = frame, FrameIndex = frameIndex,
        };
    }

    private static bool Allows(Match match, string content, string phase, string actorId, string teamId)
    {
        // Check the actual handset, not the teams delegated to Solo regia.
        // A captain who is also the organizer can judge as a captain. An
        // organizer lending a phone still uses the separate performer view.
        if (phase != "closed" && (content is "answer" or "forbidden" or "prompt") &&
            (match.Game == "words" || IsOralClue(match)))
        {
            if (actorId.Length > 0 && actorId != match.OwnerId && actorId == Controller(match)) return true;
            if (teamId.Length == 0 || teamId == match.CurrentTeamId) return false;
            var captain = match.ControlMode=="officials" &&
                match.Teams.Any(team => team.Id==teamId && team.OfficialId==actorId);
            if (match.Game=="words")
                return match.ActiveTrial?.Opponents!=false && (captain ||
                    actorId!=match.OwnerId && match.ActiveTrial?.AllOpponents==true);
            return content=="answer" && captain && match.Phase=="verdict"
                && match.Proposal is { Value:"correct" } claim && claim.TeamId==match.CurrentTeamId;
        }
        if (actorId == match.OwnerId && phase != "closed" &&
            (content is "answer" or "forbidden" or "submission" || content == "prompt" && !IsPublic(match)))
            return false;
        if (match.Game == "draw" && content == "drawing" && (actorId == "tv" || actorId == match.DrawingMemberId)) return true;
        if(phase!="closed" && actorId!="tv" && actorId!=match.OwnerId && match.ActiveTrial?.Phones==false
            && IsPublic(match) && match.Game!="order" && content is "frame" or "prompt" or "drawing") return false;
        if (match.Game == "morph" && content == "frame" && phase != "closed") return true;
        if (match.Game == "order" && content == "prompt") return true;
        if (content == "answer" && phase != "closed" && IsPublic(match))
        {
            return false;
        }

        var rules = match.ActivityVisibility.Rules;
        return rules.Any(rule => rule.Content == content && (rule.Phase == "*" || rule.Phase == phase)
            && MatchesAudience(match, actorId, teamId, rule.Audience));
    }

    private static bool MatchesAudience(Match match, string actorId, string teamId, string audience) => audience switch
    {
        "all" => true,
        "tv" => actorId == "tv",
        "executor" => actorId.Length > 0 && actorId == Controller(match),
        "turn" => teamId.Length > 0 && teamId == match.CurrentTeamId,
        "opponents" => teamId.Length > 0 && teamId != match.CurrentTeamId,
        "booked" => teamId.Length > 0 && teamId == match.AnswerTeamId,
        "members" => teamId.Length > 0,
        _ => false,
    };

    private static void ChangeVisibility(Match match, Move move)
    {
        var module = Module(move.Game);
        Require(move.Rules is { Count: <= 120 }, "Il profilo contiene troppe regole.");
        Require(move.Rules.All(rule => rule is not null
            && rule.Content is "prompt" or "answer" or "forbidden" or "frame" or "drawing" or "submission"
            && rule.Phase is "*" or "playing" or "answering" or "verdict" or "ready" or "closed"
            && rule.Audience is "all" or "tv" or "executor" or "turn" or "opponents" or "booked" or "members"),
            "Il profilo contiene un contenuto, una fase o un destinatario non valido.");
        Require(module.Key != "words" || move.Rules.All(rule => rule.Phase == "closed"),
            "In Parole vietate puoi personalizzare solo la visibilità a carta chiusa.");
        Require(!module.Public || move.Rules.All(rule => rule.Content != "answer" || rule.Phase == "closed"),
            "Nelle prove pubbliche la soluzione è disponibile solo dopo la chiusura.");
        Require(module.Key is not ("mime" or "draw" or "lips") || move.Rules.All(rule => (rule.Content is not ("answer" or "prompt")) || rule.Phase == "closed" || rule.Audience == "executor"),
            "Il soggetto è riservato all’esecutore e, in fase di verifica, ai capisquadra avversari.");
        var current = match.VisibilityProfiles.Find(profile => profile.Game == module.Key);
        var updated = new GameVisibility { Game = module.Key, Version = (current?.Version ?? 1) + 1, Rules = move.Rules };
        match.VisibilityProfiles.RemoveAll(profile => profile.Game == module.Key);
        match.VisibilityProfiles.Add(CopyProfile(updated));
    }

    private static GameVisibility ConfiguredVisibility(Match match, GameModule module)
    {
        var overrides = match.VisibilityProfiles.Find(profile => profile.Game == module.Key);
        var overriddenContent = overrides?.Rules.Select(rule => rule.Content).ToHashSet() ?? [];
        return CopyProfile(new GameVisibility
        {
            Game = module.Key, Version = overrides?.Version ?? 1,
            Rules = [.. module.Visibility.Where(rule => !overriddenContent.Contains(rule.Content)), .. overrides?.Rules ?? []],
        });
    }

    private static GameVisibility CopyProfile(GameVisibility profile) => new()
    {
        Game = profile.Game, Version = profile.Version,
        Rules = profile.Rules.Select(rule => new VisibilityRule { Content = rule.Content, Phase = rule.Phase, Audience = rule.Audience }).ToList(),
    };

    private static Team CopyTeam(Team team) => new() { Id = team.Id, Name = team.Name, OfficialId = team.OfficialId, Score = team.Score };

    private static Member CopyMember(Member member) => new() { Id = member.Id, Name = member.Name, TeamId = member.TeamId, Offline = member.Offline, Absent = member.Absent };

    private static ScoreMove CopyScoreMove(ScoreMove move) => new()
    {
        Id = move.Id, TeamId = move.TeamId, Game = move.Game, Turn = move.Turn, Amount = move.Amount,
        Reason = move.Reason, ActorId = move.ActorId, Reverses = move.Reverses, IsResult = move.IsResult,
        WindowNumber = move.WindowNumber, ProposalVersion = move.ProposalVersion,
    };

    private static Proposal CopyProposal(Proposal proposal, bool hideReason) => new()
    {
        Version = proposal.Version, TeamId = proposal.TeamId, SubjectTeamId = proposal.SubjectTeamId,
        Value = proposal.Value, Contested = proposal.Contested, Reason = hideReason ? "" : proposal.Reason, AcceptedBy = proposal.AcceptedBy,
    };

    private static Vote? CopyVote(Vote? vote) => vote is null ? null : new Vote
    {
        TeamId = vote.TeamId, Reason = vote.Reason, YesTeamIds = [.. vote.YesTeamIds], NoTeamIds = [.. vote.NoTeamIds],
    };
}
