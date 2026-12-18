namespace MoscoGame.Core;

public sealed record BoardOptions(Dictionary<string,int> Weights, int Interval=8, int Countdown=3,
    string Confirmation="all", bool Rotate=true, bool Variety=true, int WordPasses=WordsModule.DefaultPasses, int SketchSeconds=30);
public sealed record PlayedTurn(int Turn,string TeamId,string Game,string ExecutorId,string? ForcedBy=null,string[]? MissingTeams=null);
public sealed record SketchFilter(string Scope="all",string Category="",string Audience="",int Difficulty=0);
public sealed class BoardState
{
    public SketchFilter? SketchFilter { get; set; }
    public required BoardOptions Options { get; set; }
    public required List<string> Schedule { get; set; }
    public List<PlayedTurn> History { get; set; } = [];
    public DateTimeOffset? Due { get; set; }
    public List<string> ReadyTeamIds { get; set; } = [];
    public string? ForcedBy { get; set; }
    public List<string> Unavailable { get; set; } = [];
    public bool TechnicalStop { get; set; }
    public string Notice { get; set; } = "";
    public string Player { get; set; } = "";
    public bool Generate { get; set; }
    // Private archive selection. BoardView never exposes the mask or candidate IDs.
    public bool MorphImports { get; set; }
    public bool ZoomPhotos { get; set; }
    public string MaskId { get; set; } = "";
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
    // Largest remainders over the whole table. Deal the extra appearances of
    // each game cyclically, so each team gets exactly R turns and floor/ceil
    // of its ideal quota per game, even in very short matches.
    public static List<string> Plan(BoardOptions options,int rounds,int teams,Random random)
    {
        Require(rounds is >=1 and <=20 && teams is >=2 and <=MaxTeams, "Numero di giri o squadre non valido.");
        Require(options.WordPasses is >=0 and <=10, "Sono consentiti da 0 a 10 salti per turno.");
        Require(options.SketchSeconds is >=10 and <=180,"Per il disegno AI scegli da 10 a 180 secondi.");
        var weights=options.Weights;
        Require(weights is {Count: >0 and <=13} && weights.All(p=>Games.Any(g=>g.Key==p.Key)
            && p.Value is >=1 and <=100), "Seleziona almeno una prova con peso da 1 a 100.");
        Require(options.Interval is >=2 and <=60 && options.Countdown is >=1 and <=10 &&
            options.Confirmation is "auto" or "executor" or "all","Controlla intervallo, conto alla rovescia e conferme.");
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

    private static void ConfigureBoard(Match m,Move move,DateTimeOffset now)
    {
        var options=move.Board ?? throw new InvalidOperationException("Imposta il tabellone.");
        var plan=Plan(options,move.Rounds,m.Teams.Count,Random.Shared);
        Require(!options.Weights.ContainsKey("mime") || m.Teams.All(t=>m.Members.Count(p=>p.TeamId==t.Id)>=2),
            "Per il Mimo servono due giocatori per squadra. Aggiungi i compagni o disattiva la prova.");
        if(move.Policies!=null) ConfigurePolicies(m,ValidatePolicies(move.Policies));
        m.Rounds=move.Rounds;
        m.Board=new BoardState { Options=options with { Confirmation="all" },Schedule=plan,Due=now };
        SetPhase(m,"preparing",now);
    }

    public static bool BetweenTurns(string phase) => phase is "preparing" or "boardReady" or "countdown" or "boardBlocked";

    public static bool BoardReady(Match m) => m.Board is {} b &&
        (b.ForcedBy==m.OwnerId || m.Teams.All(t=>b.ReadyTeamIds.Contains(t.Id)));

    public static void PrepareTurn(Match m,DateTimeOffset now)
    {
        var board=m.Board!;
        Require((m.Phase is "roundEnd" or "preparing" ||
            (m.Phase=="countdown" && !BoardReady(m)))
            && m.CancelVote==null,"Preparazione non disponibile.");
        m.Card=m.LastCard=null;
        m.Strokes.Clear();
        m.OrderOptions.Clear();
        m.SimultaneousAnswers.Clear();
        m.ActivityVisibility=new();
        m.TotalTicks=m.InitialTotalTicks=0;
        m.RemainingPasses=m.WindowNumber=m.FrameCount=m.FinalSeconds=0;
        m.FinalPhase=false;
        m.RoundOutcome="";
        ClearSkips(m);
        ResetAttempt(m);
        m.Game=board.Schedule[m.Turn];
        var team=m.Teams[m.Turn%m.Teams.Count];
        m.CurrentTeamId=team.Id;
        var module=Module(m.Game);
        var executor=ResolveExecutor(m,team,module,"");
        if(!module.Public && board.Options.Rotate)
            executor=m.Members.Where(p=>p.TeamId==team.Id && p.Id!=team.OfficialId)
                .OrderBy(p=>board.History.Count(h=>h.ExecutorId==p.Id))
                .ThenBy(p=>board.History.FindLastIndex(h=>h.ExecutorId==p.Id))
                .Select(p=>p.Id).FirstOrDefault() ?? executor;
        m.ExecutorId=executor;
        board.Notice="";
        board.ReadyTeamIds.Clear();
        board.ForcedBy=null;
        board.Due=null;
        SetPhase(m,"boardReady",now);
        if(m.Turn==0) RotateWindow(m);
    }

    private static void ChangeExecutor(Match m,string memberId)
    {
        Require(memberId.Length>0,"Indica chi esegue la prova.");
        var team=m.Teams.Single(t=>t.Id==m.CurrentTeamId);
        m.ExecutorId=ResolveExecutor(m,team,Module(m.Game),memberId);
        m.Board!.ReadyTeamIds.Remove(m.CurrentTeamId);
        RotateWindow(m);
    }

    private static void ConfirmReady(Match m,string teamId,DateTimeOffset now)
    {
        var board=m.Board!;
        board.ReadyTeamIds.Add(teamId);
        if(board.ReadyTeamIds.Count<m.Teams.Count) return;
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
            Seconds=m.Game=="sketch" ? board.Options.SketchSeconds : 0,
            Passes=m.Game=="words" ? board.Options.WordPasses : null},now,card);
        var missing=board.ForcedBy==null ? null : m.Teams.Where(t=>!board.ReadyTeamIds.Contains(t.Id)).Select(t=>t.Id).ToArray();
        board.History.Add(new(m.Turn,m.CurrentTeamId,m.Game,m.ExecutorId,board.ForcedBy,missing));
        board.ReadyTeamIds.Clear();
        board.ForcedBy=null;
        board.Unavailable.Clear();
        board.Due=null;
    }

    // Swap only within this team's remaining turns. If all options are
    // exhausted, stop with an explicit retry instead of consuming a turn.
    public static void DeferTurn(Match m,DateTimeOffset now)
    {
        var b=m.Board!;
        var plan=b.Schedule;
        b.Unavailable.Add(plan[m.Turn]);
        var next=-1;
        for(int i=m.Turn+m.Teams.Count;i<plan.Count;i+=m.Teams.Count)
            if(!b.Unavailable.Contains(plan[i])) { next=i; break; }
        if(next>=0)
        {
            (plan[next],plan[m.Turn])=(plan[m.Turn],plan[next]);
            b.Notice="Risorsa non disponibile. Anticipo un’altra prova della squadra.";
            b.Due=now.AddSeconds(2);
            SetPhase(m,"preparing",now);
        }
        else
        {
            b.Notice="Prova non disponibile. Verifica carte, collegamenti e lettore, poi riprova.";
            b.Due=null;
            SetPhase(m,"boardBlocked",now);
        }
    }

    private static void Retry(Match m,DateTimeOffset now)
    {
        m.Board!.Unavailable.Clear();
        m.Board.Due=now;
        m.Board.Notice="";
        SetPhase(m,"preparing",now);
    }

    public static bool HasWordTime(Match m,DateTimeOffset now) =>
        CurrentTotal(m,now)>0;
}
