namespace MoscoGame.Core;

// Keep only the current turn until a possible cancellation has been resolved.
// An activity can use several words, each with its own time and outcome.
public sealed record CardSample(string CardId, string Outcome, int ElapsedMs, int Clues);

public static partial class Engine
{
    private static void Sample(Match match, string outcome, DateTimeOffset now)
    {
        if (match.Card is not {} card || outcome=="cancelled") return;
        var remaining=CurrentTotal(match,now);
        var start=match.CardStartedTicks ?? match.InitialTotalTicks;
        match.CardStartedTicks=remaining;
        // A local player's track identifier can be user-supplied. Never store it
        // in statistics. Only the server-selected song sheet has an archive ID.
        if (card.Game=="music" && card.ArchiveSongId==null) return;
        var id=card.ArchiveSongId is {} song ? "song-"+song : card.Id;
        var clues=card.Game switch
        {
            "person"=>PartyGameRules.RevealCount(card.Items.Count,match.InitialTotalTicks,remaining),
            "guillotine"=>card.Items.Count,
            _=>0
        };
        match.CardSamples.Add(new(id,outcome,Milliseconds(Math.Max(0,start-remaining)),clues));
    }
}
