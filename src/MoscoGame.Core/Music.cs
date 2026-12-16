namespace MoscoGame.Core;

internal sealed class MusicModule() : ProgressiveModule("music", 30, 12)
{
    public override bool Matches(Card card, string submission)
    {
        var response = AnswerMatching.Normalize(submission);
        // A near-match or an erroneous alias must not make the artist a valid title.
        if (response == AnswerMatching.Normalize(card.Explanation) &&
            response != AnswerMatching.Normalize(card.Answer)) return false;
        return base.Matches(card, submission);
    }

    public override bool CanCredit(Match match) => base.CanCredit(match) && match.AnswerMatches == true;

    // Audio state changes are asynchronous. All transitions into a running
    // clock, including restore and the end of a voted pause, go through here.
    internal static string Barrier(string previous, string target) => (previous, target) switch
    {
        ("lobby" or "roundEnd" or "countdown", "playing") => "musicStart",
        ("musicStart" or "musicResume", "playing") => "playing",
        (_, "playing") => "musicResume",
        ("playing", "pauseVote") => "musicPause",
        ("playing" or "suspended", "answering") => "musicPause",
        _ => target,
    };
}

public static partial class Engine
{
    // The transport verifies the track and expected playback state first.
    // Window changes on every transition, fencing stale or duplicate replies.
    public static bool ConfirmMusic(Match match, string window, DateTimeOffset now)
    {
        if (match.Game != "music" || window != match.Window ||
            match.MusicPendingSince is not { } since || now < since) return false;
        var target = match.Phase switch
        {
            "musicStart" or "musicResume" => "playing",
            "musicPause" when match.PauseVote is not null => "pauseVote",
            "musicPause" when match.AnswerTeamId.Length > 0 => "answering",
            _ => null,
        };
        if (target is null) return false;
        SetPhase(match, target, now);
        return true;
    }

    public static bool HoldMusic(Match match, string window, DateTimeOffset now)
    {
        if (match.Game != "music" || window != match.Window ||
            match.Phase is "suspended" or "lobby" || IsClosed(match.Phase)) return false;
        Suspend(match, now);
        return true;
    }
}
