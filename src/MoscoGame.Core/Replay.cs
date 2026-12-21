namespace MoscoGame.Core;

public static partial class Engine
{
    public static bool IsPublicGame(string game) => Module(game).Public;

    internal static bool CanRepeat(Match m) =>
        m.Phase=="roundEnd" && m.CancelVote==null && IsPublicGame(m.Game) &&
        (m.Turn>0 && m.Card!=null || m.RoundOutcome=="songSkipped" && m.Game=="music" && m.Board==null);

    private static void Repeat(Match m,DateTimeOffset now,Card? card)
    {
        Require(CanRepeat(m),"Questa prova non può essere ripetuta.");
        if(m.Board is {} board)
        {
            // Override just the next scheduled activity. Team rotation, the ready
            // gate and countdown are the same as for any other public round.
            board.Schedule[m.Turn]=m.Game;
            m.Card=m.LastCard=null;
            ResetAttempt(m);
            m.OrderOptions.Clear();
            m.SimultaneousAnswers.Clear();
            m.RoundOutcome="";
            board.ReadyTeamIds.Clear();
            board.ForcedBy=null;
            board.Notice="";
            board.Due=now;
            SetPhase(m,"preparing",now);
            return;
        }
        Start(m,new Move {Game=m.Game,Skip=m.Skip},now,card);
    }
}
