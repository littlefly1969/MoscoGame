namespace MoscoGame.Core;

public sealed class Card
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool MusicSubstituted { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ArchiveSongId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int[][]? Ink { get; set; }
    public string Id { get; set; } = "";
    public string Game { get; set; } = "";
    public string Prompt { get; set; } = "";
    public string Answer { get; set; } = "";
    public List<string> Forbidden { get; set; } = [];
    public List<string> Frames { get; set; } = [];
    public List<string> Items { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? SongFacts { get; set; }
    public List<string> Variants { get; set; } = [];
    public string Explanation { get; set; } = "";
}

public sealed class Team
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string OfficialId { get; set; } = "";
    public int Score { get; set; }
}

public sealed class Member
{
    public bool Offline { get; set; }
    // Independent of whether the player has a phone. Skips future rotations only.
    public bool Absent { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string TeamId { get; set; } = "";
}

// Retain the original point value, never the text of a rejected answer.
public sealed record RejectedAnswer(string TeamId,int WindowNumber,int Points,string? PenaltyId);

public sealed class Match
{
    // Zero retains the old protocol for saved matches and clients predating single-action starts.
    public int StartCountdown { get; set; }
    public DateTimeOffset? ManualDue { get; set; }
    public DateTimeOffset? WinnersAt { get; set; }
    public long? CardStartedTicks { get; set; }
    public List<CardSample> CardSamples { get; set; } = [];
    public bool SamplesRecorded { get; set; }
    // Private to the performer on a borrowed organizer handset. Never projected to the room.
    public Guid? PerformerKey { get; set; }
    public Dictionary<string,TrialRule> Trials { get; set; } = [];
    public TrialRule? ActiveTrial => Trials.GetValueOrDefault(Game);
    public RejectedAnswer? LastError { get; set; }
    public List<string> PerformerHistory { get; set; } = [];
    public BoardSettings? BoardSettings { get; set; }
    public BoardState? Board { get; set; }
    public List<PlayedTurn>? PreviousBoardTurns { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public string Phase { get; set; } = "lobby";
    public string Game { get; set; } = "";
    public long Revision { get; set; }
    public List<Team> Teams { get; set; } = [];
    public List<Member> Members { get; set; } = [];
    public int Rounds { get; set; } = 3;
    // Missing in existing saves. Zero keeps the fixed number of rounds.
    public int ScoreTarget { get; set; }
    public int Turn { get; set; }
    public string CurrentTeamId { get; set; } = "";
    public string ControlMode { get; set; } = "officials";
    // Legacy rooms without a setting used fixed rosters. Create sets the new default.
    public string TurnMode { get; set; } = "auto";
    public string ExecutorId { get; set; } = "";
    public string AnswerTeamId { get; set; } = "";
    public int WindowNumber { get; set; }
    public string Window { get; set; } = "";
    public long WindowSequence { get; set; }
    public PublicPolicies Policies { get; set; } = new();
    public bool PoliciesConfigured { get; set; }
    public bool FinalPhase { get; set; }
    public int FinalSeconds { get; set; }
    public int FrameCount { get; set; }
    public Dictionary<string, int> SkipRemaining { get; set; } = [];
    // PostgreSQL JSONB does not preserve the insertion order of map keys.
    public List<string> SkipOrder { get; set; } = [];
    public string SkippedTeamId { get; set; } = "";
    public bool Skip { get; set; }
    public int RemainingPasses { get; set; }
    public long InitialTotalTicks { get; set; }
    public long TotalTicks { get; set; }
    public long ResponseTicks { get; set; }
    public int ResponseSeconds { get; set; }
    public DateTimeOffset? ClockStartedAt { get; set; }
    public DateTimeOffset? FeedbackUntil { get; set; }
    // Private transport checkpoint, never part of RoomView.
    public string MusicPlayer { get; set; } = "";
    public string MusicActivity { get; set; } = "";
    public int MusicPosition { get; set; }
    public long MusicAnchorTicks { get; set; }
    public DateTimeOffset? MusicPendingSince { get; set; }
    public string SuspendedPhase { get; set; } = "";
    public string PausedPhase { get; set; } = "";
    public Card? Card { get; set; }
    public Card? LastCard { get; set; }
    public List<string> UsedCardIds { get; set; } = [];
    public List<string> UsedCardKeys { get; set; } = [];
    public string Submission { get; set; } = "";
    public bool TimedOut { get; set; }
    public bool? AnswerMatches { get; set; }
    public Proposal? Proposal { get; set; }
    public int ProposalVersion { get; set; }
    public Vote? PauseVote { get; set; }
    public Vote? CancelVote { get; set; }
    public List<string> ResumeTeamIds { get; set; } = [];
    public List<string> PauseResumeTeamIds { get; set; } = [];
    public List<ScoreMove> Moves { get; set; } = [];
    public string DrawingMemberId { get; set; } = "";
    public List<List<List<double>>> Strokes { get; set; } = [];
    public List<GameVisibility> VisibilityProfiles { get; set; } = [];
    public GameVisibility ActivityVisibility { get; set; } = new();
    public List<GameTiming> Timings { get; set; } = [];
    public string RoundOutcome { get; set; } = "";
    public List<string> OrderOptions { get; set; } = [];
    public Dictionary<string, string> SimultaneousAnswers { get; set; } = [];
}

public sealed record TrialRule(int Seconds, int ResponseSeconds, int Points, int OtherPoints=2,
    int Passes=3, int Violation=1, bool Confirm=true, bool Opponents=true, bool Declining=true,
    bool PartialCredit=false, bool Spoken=false, string Paper="choose", int Pace=100,
    bool Sequential=false, bool Phones=true, bool AllOpponents=false);

public sealed class Move
{
    public int StartCountdown { get; set; }
    public Guid? PerformerKey { get; set; }
    public Dictionary<string,TrialRule>? Trials { get; set; }
    public BoardOptions? Board { get; set; }
    public PublicPolicies? Policies { get; set; }
    public string Type { get; set; } = "";
    public string TeamId { get; set; } = "";
    public string MemberId { get; set; } = "";
    public string Game { get; set; } = "";
    public string Value { get; set; } = "";
    public string Window { get; set; } = "";
    public string Reason { get; set; } = "";
    public int Seconds { get; set; }
    public int ResponseSeconds { get; set; }
    public bool Skip { get; set; }
    public int Rounds { get; set; }
    public int ScoreTarget { get; set; }
    public int? Passes { get; set; }
    public List<VisibilityRule> Rules { get; set; } = [];
}

public sealed class GameTiming
{
    public string Game { get; set; } = "";
    public int Seconds { get; set; }
    public int ResponseSeconds { get; set; }
    public int Passes { get; set; }
}

public sealed class GameVisibility
{
    public string Game { get; set; } = "";
    public int Version { get; set; } = 1;
    public List<VisibilityRule> Rules { get; set; } = [];
}

public sealed class VisibilityRule
{
    public string Content { get; set; } = "";
    public string Phase { get; set; } = "";
    public string Audience { get; set; } = "";
}

public sealed class Proposal
{
    public int Version { get; set; }
    public string TeamId { get; set; } = "";
    public string SubjectTeamId { get; set; } = "";
    public string Value { get; set; } = "";
    public bool Contested { get; set; }
    public string Reason { get; set; } = "";
    public string AcceptedBy { get; set; } = "";
}

public sealed class Vote
{
    public string TeamId { get; set; } = "";
    public string Reason { get; set; } = "";
    public List<string> YesTeamIds { get; set; } = [];
    public List<string> NoTeamIds { get; set; } = [];
}

public sealed class ScoreMove
{
    public string Id { get; set; } = "";
    public string TeamId { get; set; } = "";
    public string Game { get; set; } = "";
    public int Turn { get; set; }
    public int WindowNumber { get; set; }
    public int? ProposalVersion { get; set; }
    public int Amount { get; set; }
    public string Reason { get; set; } = "";
    public string ActorId { get; set; } = "";
    public string Reverses { get; set; } = "";
    public bool IsResult { get; set; }
}

public sealed class RoomView
{
    public int? CountdownMs { get; set; }
    public int? RevealMs { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool MusicSubstituted { get; set; }
    public string CorrectionTeamId { get; set; } = "";
    public Dictionary<string,List<string>> TeamActions { get; set; } = [];
    public string ControllerId { get; set; } = "";
    public bool SongClues { get; set; }
    public bool SongArchive { get; set; }
    public TrialRule? Trial { get; set; }
    public int WordPasses { get; set; }
    public BoardView? Board { get; set; }
    public List<PlayedTurn>? PreviousBoardTurns { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public string ViewerId { get; set; } = "";
    public string Phase { get; set; } = "";
    public string Game { get; set; } = "";
    public long Revision { get; set; }
    public List<Team> Teams { get; set; } = [];
    public List<Member> Members { get; set; } = [];
    public string TeamId { get; set; } = "";
    public string CurrentTeamId { get; set; } = "";
    public string ControlMode { get; set; } = "officials";
    public string TurnMode { get; set; } = "auto";
    public string ExecutorId { get; set; } = "";
    public string AnswerTeamId { get; set; } = "";
    public string Window { get; set; } = "";
    public int WindowNumber { get; set; }
    public PublicPolicies Policies { get; set; } = new();
    public bool FinalPhase { get; set; }
    public int FinalSeconds { get; set; }
    public int FrameCount { get; set; }
    public Dictionary<string, int> SkipRemaining { get; set; } = [];
    public List<string> EligibleTeamIds { get; set; } = [];
    public bool Simultaneous { get; set; }
    public bool HasSubmitted { get; set; }
    public int SubmittedCount { get; set; }
    public List<SimultaneousResult> SimultaneousResults { get; set; } = [];
    public int RemainingMs { get; set; }
    public int ResponseRemainingMs { get; set; }
    public int RemainingPasses { get; set; }
    public int Turn { get; set; }
    public int Round { get; set; }
    public int Rounds { get; set; }
    public int ScoreTarget { get; set; }
    public List<ScoreMove> Moves { get; set; } = [];
    public List<string> Winners { get; set; } = [];
    public string RoundOutcome { get; set; } = "";
    public List<string> Actions { get; set; } = [];
    public CardView? Card { get; set; }
    public CardView? LastCard { get; set; }
    public string DrawingMemberId { get; set; } = "";
    public List<List<List<double>>> Strokes { get; set; } = [];
    public string Submission { get; set; } = "";
    public bool TimedOut { get; set; }
    public bool? AnswerMatches { get; set; }
    public bool CanProposeCorrect { get; set; }
    public Proposal? Proposal { get; set; }
    public Vote? PauseVote { get; set; }
    public Vote? CancelVote { get; set; }
    public List<string> ResumeTeamIds { get; set; } = [];
    public int VisibilityVersion { get; set; }
    public List<GameVisibility> VisibilityProfiles { get; set; } = [];
}

public sealed class CardView
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SketchView? Sketch { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? SongFacts { get; set; }
    public string[] MaskedWords { get; set; } = [];
    public List<string> Items { get; set; } = [];
    public string Prompt { get; set; } = "";
    public string Answer { get; set; } = "";
    public List<string> Variants { get; set; } = [];
    public List<string> Forbidden { get; set; } = [];
    public string Frame { get; set; } = "";
    public int FrameIndex { get; set; }
    public string Explanation { get; set; } = "";
}

public sealed record SimultaneousResult(string TeamId, bool Submitted, bool Correct);
