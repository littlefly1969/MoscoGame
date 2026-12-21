namespace MoscoGame.Core;

public static partial class Engine
{
    private static void Pause(Match match, string teamId, DateTimeOffset now)
    {
        match.PausedPhase = match.Phase;
        match.PauseVote = NewVote(teamId, "");
        match.PauseResumeTeamIds.Clear();
        SetPhase(match, "pauseVote", now);
    }

    private static void Cancel(Match match, string teamId, string reason)
    {
        match.CancelVote = NewVote(teamId, BoundedText(reason, 300, "Motivo dell'annullamento", allowEmpty: true));
    }

    private static Vote NewVote(string teamId, string reason) => new() { TeamId = teamId, Reason = reason, YesTeamIds = [teamId] };

    private static void VoteOnConsultation(Match match, string actorId, string teamId, bool yes, DateTimeOffset now)
    {
        if (match.Phase != "suspended" && match.PauseVote is { } pause)
        {
            (yes ? pause.YesTeamIds : pause.NoTeamIds).Add(teamId);
            ResolvePauseVote(match, pause, actorId, now);
            return;
        }

        var cancellation = match.CancelVote!;
        if (!yes)
        {
            match.CancelVote = null;
            if (match.Board!=null && match.Phase=="roundEnd") match.Board.Due=now.AddSeconds(match.Board.Options.Interval);
            if (match.Phase == "roundEnd" && GoalReached(match))
                SetPhase(match, "finished", now);
            return;
        }

        cancellation.YesTeamIds.Add(teamId);
        if (cancellation.YesTeamIds.Count == match.Teams.Count)
        {
            ApplyCancellation(match, actorId, now);
        }
    }

    private static void ResolvePauseVote(Match match, Vote vote, string actorId, DateTimeOffset now)
    {
        var majority = match.Teams.Count / 2 + 1;
        if (vote.YesTeamIds.Count >= majority)
        {
            match.PauseVote = null;
            SetPhase(match, "paused", now);
            return;
        }

        if (match.Teams.Count - vote.NoTeamIds.Count < majority)
        {
            match.PauseVote = null;
            AddScore(match, vote.TeamId, -1, "Pausa respinta", actorId, isResult: false);
            EndPause(match, now);
        }
    }

    private static void ApplyCancellation(Match match, string actorId, DateTimeOffset now)
    {
        var reversed = match.Moves.Where(m=>m.Turn==match.Turn && m.Reverses.Length>0)
            .Select(m=>m.Reverses).ToHashSet();
        var results = match.Moves.Where(move => move.Turn == match.Turn && move.IsResult
            && move.Reverses.Length == 0 && !reversed.Contains(move.Id)).ToArray();
        foreach (var result in results)
        {
            AddScore(match, result.TeamId, -result.Amount, "Compensazione per annullamento", actorId, isResult: false, result.Id);
        }

        match.CancelVote = null;
        Close(match, "cancelled", now);
    }

    private static void Resume(Match match, string teamId, DateTimeOffset now)
    {
        match.PauseResumeTeamIds.Add(teamId);
        if (match.PauseResumeTeamIds.Count == match.Teams.Count)
            EndPause(match, now);
    }

    private static void EndPause(Match match, DateTimeOffset now)
    {
        var phase = match.PausedPhase;
        match.PausedPhase = "";
        match.PauseResumeTeamIds.Clear();
        SetPhase(match, phase, now);
        ResolveLegacyAttempt(match, now);
    }

    private static void Suspend(Match match, DateTimeOffset now)
    {
        match.SuspendedPhase = match.Phase=="manualCountdown" && match.Game=="music" ? "manualReady" : match.Phase;
        match.ManualDue=null;
        SetPhase(match, "suspended", now);
    }

    private static void Restore(Match match, DateTimeOffset now)
    {
        var phase = match.SuspendedPhase;
        match.SuspendedPhase = "";
        if(phase=="manualCountdown") match.ManualDue=now.AddSeconds(match.StartCountdown);
        if(match.Board!=null) match.Board.TechnicalStop=false;
        if(match.Board is {} board && board.Due!=null)
            board.Due=now.AddSeconds(phase=="countdown" ? board.Options.Countdown : board.Options.Interval);
        SetPhase(match, phase, now);
        ResolveLegacyAttempt(match, now);
    }
}
