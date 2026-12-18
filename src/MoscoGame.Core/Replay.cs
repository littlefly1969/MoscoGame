namespace MoscoGame.Core;

public static partial class Engine
{
    // A repeat is another scored attempt in the same slot. Never reopen a finished match.
    public static bool IsPublicGame(string game) => Module(game).Public;

    internal static bool CanRepeat(Match m) =>
        m.Phase=="roundEnd" && m.CancelVote==null && m.Turn>0 && m.Card!=null &&
        IsPublicGame(m.Game);

    private static void Repeat(Match m,DateTimeOffset now,Card? card)
    {
        Require(CanRepeat(m),"Questa prova non può essere ripetuta.");
        if(m.Board is {} board)
        {
            // QueueTurn will replace the prefetched next slot. The ordinary ready
            // gate and countdown run again, then Launch restores the turn number.
            m.Turn--;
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
        // Validate before moving the cursor. The public command cannot override
        // the game, policy, team, times or source of the original attempt.
        Require(SelectCard(m,Module(m.Game),card)!=null,"Nessuna nuova carta per ripetere la prova.");
        m.Turn--;
        Start(m,new Move {Game=m.Game,Skip=m.Skip},now,card);
    }
}
