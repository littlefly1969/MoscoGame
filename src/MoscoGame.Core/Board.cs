namespace MoscoGame.Core;

public sealed record BoardOptions(Dictionary<string,int> Weights, int Interval=8, int Countdown=3,
    string Confirmation="all", bool Rotate=true, bool Variety=true, int WordPasses=WordsModule.DefaultPasses, int SketchSeconds=SketchModule.DefaultSeconds);
public sealed record PlayedTurn(int Turn,string TeamId,string Game,string ExecutorId,string? ForcedBy=null,string[]? MissingTeams=null);
public sealed record SketchFilter(string Scope="all",string Category="",string Audience="",int Difficulty=0);
// Source selection and AI guidance are private to the organiser, never part of BoardView.
public sealed record GameSource(string Mode="deck",string[]? Decks=null,string Instructions="",string Topic="",int Difficulty=0,
    string Audience="",string Period="",string Exclusions="",string Category="",bool SongArchive=false);
public sealed record Handoff(string Support, string Sheet, Guid? Key);

public sealed class BoardState
{
    // Selected before the countdown. No card or performer key in BoardView.
    public Handoff? Handoff { get; set; }
    public SketchFilter? SketchFilter { get; set; }
    public required BoardOptions Options { get; set; }
    public required List<string> Schedule { get; set; }
    public List<PlayedTurn> History { get; set; } = [];
    public DateTimeOffset? Due { get; set; }
    public List<string> ReadyTeamIds { get; set; } = [];
    public string? ForcedBy { get; set; }
    public bool TechnicalStop { get; set; }
    public string Notice { get; set; } = "";
    public string Player { get; set; } = "";
    public Dictionary<string,GameSource> Sources { get; set; } = [];
    // Read-only compatibility with boards saved before per-game sources.
    public bool Generate { get; set; }
    // Only the archive filters are needed to prepare the next portrait.
    public string PortraitScope { get; set; } = "mine";
    public string Category { get; set; } = "";
    public bool MusicConsent { get; set; }
    public bool EchoSong { get; set; }
    public bool SongClues { get; set; }
    public bool SongArchive { get; set; }
}
public sealed record BoardView(BoardOptions Options,List<PlayedTurn> History,int? DelayMs,string Notice,List<string> ReadyTeamIds);

public static partial class Engine
{
    private static void ValidateBoard(BoardOptions options,int teams)
    {
        Require(teams is >=2 and <=MaxTeams, "Numero di squadre non valido.");
        Require(options.WordPasses is >=0 and <=10, "Sono consentiti da 0 a 10 salti per turno.");
        Require(options.SketchSeconds is >=10 and <=180,"Per il disegno AI scegli da 10 a 180 secondi.");
        var weights=options.Weights;
        Require(weights is {Count: >0} && weights.Count <= Games.Length && weights.All(p=>Games.Any(g=>g.Key==p.Key)
            && p.Value is >=1 and <=100), "Seleziona almeno una prova con peso da 1 a 100.");
        Require(options.Interval is >=2 and <=60 && options.Countdown is >=1 and <=10 &&
            options.Confirmation is "auto" or "executor" or "all","Controlla intervallo, conto alla rovescia e conferme.");
    }

    // Largest remainders over the whole table. Deal the extra appearances of
    // each game cyclically, so each team gets exactly R turns and floor/ceil
    // of its ideal quota per game, even in very short matches.
    public static List<string> Plan(BoardOptions options,int rounds,int teams,Random random)
    {
        ValidateBoard(options,teams);
        Require(rounds is >=1 and <=20, "Scegli da 1 a 20 giri.");
        var weights=options.Weights;
        int n=rounds*teams, total=weights.Values.Sum();
        var keys=weights.Keys.OrderByDescending(g=>weights[g]*n%total).ThenBy(_=>random.Next()).ToArray();
        int extras=n-keys.Sum(g=>weights[g]*n/total);
        var order=Enumerable.Range(0,teams).OrderBy(_=>random.Next()).ToArray();
        var quota=new int[teams,keys.Length];
        int cursor=0;
        for(int i=0;i<keys.Length;i++)
        {
            int count=weights[keys[i]]*n/total+(i<extras?1:0);
            for(int j=0;j<count;j++) quota[order[cursor++%teams],i]++;
        }
        var used=new int[teams,keys.Length];
        List<string> plan=[];
        for(int k=0;k<n;k++)
        {
            int t=k%teams, round=k/teams, best=-1;
            double high=double.NegativeInfinity;
            for(int i=0;i<keys.Length;i++)
            {
                int left=quota[t,i]-used[t,i];
                if(left==0) continue;
                // Prioritise games lagging their expected progress. Reserve enough
                // gaps for the most frequent game before spending a scarce gap.
                double score=(round+1.0)*quota[t,i]/rounds-used[t,i]+random.NextDouble();
                if(options.Variety)
                {
                    if(left*2>rounds-round) score+=20;
                    if(k>=teams && plan[k-teams]==keys[i]) score-=10;
                    if(k>0 && plan[k-1]==keys[i]) score-=1.5;
                }
                if(score>high) { high=score; best=i; }
            }
            used[t,best]++;
            plan.Add(keys[best]);
        }
        return plan;
    }

    // A race to a score has no known length. Commit just the next draw, so
    // retries, suspension and prefetch all see the same game. Favour the most
    // under-represented games on this team, even when their weight is small.
    private static void PlanNext(BoardState board,int teams)
    {
        var schedule=board.Schedule;
        int turn=schedule.Count;
        var weights=board.Options.Weights;
        var counts=schedule.Where((_,i)=>i%teams==turn%teams).CountBy(game=>game).ToDictionary();
        double total=weights.Values.Sum();
        double Priority(string game)
        {
            double owed=(turn/teams+1.0)*weights[game]/total-counts.GetValueOrDefault(game);
            if(board.Options.Variety)
            {
                if(turn>=teams && schedule[turn-teams]==game) owed-=0.5;
                if(turn>0 && schedule[^1]==game) owed-=0.5;
            }
            return owed+Random.Shared.NextDouble();
        }
        schedule.Add(weights.Keys.MaxBy(Priority)!);
    }

    private static void SetTrials(Match match, Move move)
    {
        if(move.Trials is not {} rules) return;
        foreach(var (game,r) in rules)
        {
            var module=Module(game);
            Require(move.Type=="board" ? move.Board!.Weights.ContainsKey(game) : move.Game==game,
                "Configura solo le prove selezionate.");
            Require(r is { Seconds: >=1 and <=600, ResponseSeconds: >=1 and <=180,
                Points: >=1 and <=20, OtherPoints: >=1 and <=20, Passes: >=0 and <=10,
                Violation: >=0 and <=10, Pace: 100 or 125 or 150 or 200,
                Paper: "choose" or "paper" or "sheet" } && (!r.Spoken || game is "mime" or "lips"), "Controlla le regole della prova.");
            var timing=ResolveTiming(match,new Move { Seconds=r.Seconds,ResponseSeconds=r.ResponseSeconds,
                Passes=game=="words" ? r.Passes : null },module);
            match.Timings.RemoveAll(t=>t.Game==game);
            match.Timings.Add(timing);
            // Older clients saved a switch for written mime and lip-reading answers.
            match.Trials[game]=game is "mime" or "lips" ? r with { Spoken=true } : r;
        }
    }

    private static void ConfigureBoard(Match m,Move move,DateTimeOffset now)
    {
        var options=move.Board ?? throw new InvalidOperationException("Imposta il tabellone.");
        Require(move.ScoreTarget>=0, "Scegli un punteggio da raggiungere positivo.");
        List<string> plan;
        if(move.ScoreTarget>0)
        {
            ValidateBoard(options,m.Teams.Count);
            plan=[];
        }
        else plan=Plan(options,move.Rounds,m.Teams.Count,Random.Shared);
        Require(!options.Weights.Keys.Any(game=>!IsPublicGame(game)) || m.Teams.All(t=>HasPair(m,t.Id)),
            "Per le prove di squadra servono due persone presenti per squadra. Aggiorna le formazioni.");
        if(move.Policies!=null) ConfigurePolicies(m,ValidatePolicies(move.Policies));
        SetTrials(m,move);
        m.ScoreTarget=move.ScoreTarget;
        m.Rounds=m.ScoreTarget>0 ? 0 : move.Rounds;
        // Old presets may request automatic start. A modern turn always needs its starter.
        if (m.StartCountdown>0 && options.Confirmation=="auto") options=options with { Confirmation="executor" };
        if (m.StartCountdown==0 && move.Trials==null) options=options with { Confirmation="all" };
        m.Board=new BoardState { Options=options,Schedule=plan,Due=now };
        if(m.ScoreTarget>0) PlanNext(m.Board,m.Teams.Count);
        SetPhase(m,"preparing",now);
    }

    public static bool BetweenTurns(string phase) => phase is "manualReady" or "manualCountdown" or "preparing" or "boardReady" or "countdown" or "boardBlocked";

    public static bool BoardReady(Match m) => m.Board is {} b &&
        (b.ForcedBy==m.OwnerId || b.Options.Confirmation=="auto" ||
         b.Options.Confirmation=="executor" && b.ReadyTeamIds.Contains(m.CurrentTeamId) || m.Teams.All(t=>b.ReadyTeamIds.Contains(t.Id)));

    public static void PrepareTurn(Match m,DateTimeOffset now)
    {
        var board=m.Board!;
        Require((m.Phase is "roundEnd" or "preparing" ||
            (m.Phase=="countdown" && !BoardReady(m)))
            && m.CancelVote==null,"Preparazione non disponibile.");
        var team=ResetForPreparation(m);
        var module=Module(m.Game);
        if (!module.Public && WaitForPair(m,team,now)) return;
        m.ExecutorId=ResolveExecutor(m,team,module,"");
        board.Notice="";
        board.Handoff=null;
        board.ReadyTeamIds.Clear();
        board.ForcedBy=null;
        board.Due=null;
        SetPhase(m,"boardReady",now);
        if(m.Turn==0) RotateWindow(m);
        if(board.Options.Confirmation=="auto") BeginCountdown(m,now);
    }

    private static Team ResetForPreparation(Match m)
    {
        m.Card=m.LastCard=null;
        m.Strokes.Clear();
        m.DrawingMemberId="";
        m.OrderOptions.Clear();
        m.SimultaneousAnswers.Clear();
        m.ActivityVisibility=new();
        m.TotalTicks=m.InitialTotalTicks=0;
        m.RemainingPasses=m.WindowNumber=m.FrameCount=m.FinalSeconds=0;
        m.FinalPhase=false;
        m.RoundOutcome="";
        ClearSkips(m);
        ResetAttempt(m);
        m.Game=m.Board!.Schedule[m.Turn];
        var team=m.Teams[m.Turn%m.Teams.Count];
        m.CurrentTeamId=team.Id;
        return team;
    }

    // No alternative song (or Echo offline). Only the host can explicitly
    // leave automatic scheduling. The blocked slot was never launched.
    private static void ContinueManual(Match m, DateTimeOffset now)
    {
        ResetForPreparation(m);
        m.PreviousBoardTurns=m.Board!.History;
        m.PerformerHistory=m.PreviousBoardTurns.Select(t=>t.ExecutorId).ToList();
        m.Board=null;
        m.ExecutorId=m.MusicPlayer=m.MusicActivity="";
        m.CardSamples.Clear();
        m.RoundOutcome="songSkipped";
        SetPhase(m,"roundEnd",now);
        if (m.Turn==0) RotateWindow(m);
    }

    private static void ChangeExecutor(Match m,string memberId)
    {
        Require(memberId.Length>0,"Indica chi esegue la prova.");
        var team=m.Teams.Single(t=>t.Id==m.CurrentTeamId);
        m.ExecutorId=ResolveExecutor(m,team,Module(m.Game),memberId);
        if (m.Board is {} board)
        {
            board.ReadyTeamIds.Remove(m.CurrentTeamId);
            board.Handoff=null;
            if (m.Phase=="teamReady" && board.History.Count>0)
                board.History[^1]=board.History[^1] with {ExecutorId=m.ExecutorId};
        }
        else if (m.PerformerHistory.Count>0) m.PerformerHistory[^1]=m.ExecutorId;
        RotateWindow(m);
    }

    private static void ConfirmReady(Match m,string teamId,DateTimeOffset now)
    {
        if (m.Phase=="manualReady")
        {
            BeginManualCountdown(m,now);
            return;
        }
        var board=m.Board!;
        board.ReadyTeamIds.Add(teamId);
        if(!BoardReady(m)) return;
        BeginCountdown(m,now);
    }

    private static void BeginCountdown(Match m,DateTimeOffset now,string? forcedBy=null)
    {
        var board=m.Board!;
        board.ForcedBy=forcedBy;
        if(forcedBy!=null) board.Notice="Avvio di emergenza confermato dalla regia.";
        board.Due=now.AddSeconds(board.Options.Countdown);
        SetPhase(m,"countdown",now);
    }

    public static void Launch(Match m,Card card,DateTimeOffset now)
    {
        var board=m.Board!;
        Require(m.Phase=="countdown" && board.Due<=now && card.Game==board.Schedule[m.Turn]
            && BoardReady(m),
            "Attendi la partenza del turno.");
        Start(m,new Move {Game=m.Game,MemberId=m.ExecutorId,
            Seconds=m.ActiveTrial?.Seconds ?? (m.Game=="sketch" ? board.Options.SketchSeconds : 0),
            Passes=m.Game=="words" ? m.ActiveTrial?.Passes ?? board.Options.WordPasses : null},now,card);
        if(board.Handoff is {} handoff)
        {
            ValidateHandoff(m, handoff);
            ApplyHandoff(m, handoff);
            board.Handoff=null;
            SetPhase(m,"playing",now);
        }
        var missing=board.ForcedBy==null ? null : m.Teams.Where(t=>!board.ReadyTeamIds.Contains(t.Id)).Select(t=>t.Id).ToArray();
        board.History.Add(new(m.Turn,m.CurrentTeamId,m.Game,m.ExecutorId,board.ForcedBy,missing));
        if(m.ScoreTarget>0) PlanNext(board,m.Teams.Count);
        board.ReadyTeamIds.Clear();
        board.ForcedBy=null;
        board.Due=null;
    }

    // Never consume or replace a scheduled turn when its selected source fails.
    public static void DeferTurn(Match m,DateTimeOffset now)
    {
        var b=m.Board!;
        b.Notice="Prova non disponibile. Verifica carte, collegamenti ed Echo, poi riprova.";
        b.Due=null;
        SetPhase(m,"boardBlocked",now);
    }

    private static void Retry(Match m,DateTimeOffset now)
    {
        m.Board!.Due=now;
        m.Board.Notice="";
        SetPhase(m,"preparing",now);
    }

    public static bool HasWordTime(Match m,DateTimeOffset now) =>
        CurrentTotal(m,now)>0;
}
