namespace MoscoGame.Core;

internal abstract class GameModule(string key, int seconds, int responseSeconds)
{
    public string Key { get; } = key;
    public int Seconds { get; } = seconds;
    public int ResponseSeconds { get; } = responseSeconds;
    public virtual int Passes => 0;
    public virtual bool Public => false;
    public abstract IReadOnlyList<VisibilityRule> Visibility { get; }
    public virtual bool Matches(Card card, string submission) =>
        AnswerMatching.Matches(submission, card.Variants.Prepend(card.Answer));

    public virtual bool CanCredit(Match match) => (Engine.Spoken(match) || !string.IsNullOrWhiteSpace(match.Submission)) && !match.TimedOut;

    public abstract void Accept(Match match, Proposal proposal, string actorId, DateTimeOffset now, Card? nextCard);

    protected static string CreditReason(Match match,string reason) =>
        match.ActiveTrial?.Confirm!=false ? reason :
        match.Game is "words" or "draw" || Engine.Spoken(match)
            ? "Punti assegnati senza conferma" : "Risposta verificata dal gioco";

    protected static VisibilityRule Rule(string content, string audience, string phase = "*") =>
        new() { Content = content, Audience = audience, Phase = phase };
}

internal sealed class WordsModule() : GameModule("words", 60, 10)
{
    public const int DefaultPasses = 3;
    public override int Passes => DefaultPasses;
    // The executor reports an oral answer. Confirmation, when enabled, is by an opponent.
    public override bool CanCredit(Match match) => !match.TimedOut;
    public override IReadOnlyList<VisibilityRule> Visibility { get; } =
    [
        Rule("prompt", "executor"), Rule("prompt", "all", "closed"),
        Rule("answer", "executor"), Rule("answer", "opponents"), Rule("answer", "all", "closed"),
        Rule("forbidden", "executor"), Rule("forbidden", "opponents"),
    ];

    public override void Accept(Match match, Proposal proposal, string actorId, DateTimeOffset now, Card? nextCard)
    {
        var time = Engine.HasWordTime(match,now);
        var selected = time ? Engine.SelectNextWord(match, nextCard) : null;
        var correct = proposal.Value == "correct";
        Engine.AddScore(match, proposal.SubjectTeamId, correct ? match.ActiveTrial?.Points ?? 1 : -(match.ActiveTrial?.Violation ?? 1),
            correct ? CreditReason(match,"Parola indovinata") : "Violazione concordata", actorId, isResult: true);
        if (time) Engine.NextWord(match, now, selected);
        else Engine.Close(match,"timeLimit",now);
    }
}

internal abstract class TeamClueModule(string key, int seconds, string reason) : GameModule(key, seconds, 10)
{
    public override IReadOnlyList<VisibilityRule> Visibility { get; } =
    [
        Rule("prompt", "executor"), Rule("prompt", "all", "closed"),
        Rule("answer", "executor"), Rule("answer", "all", "closed"),
        Rule("submission", "all"),
    ];

    public override void Accept(Match match, Proposal proposal, string actorId, DateTimeOffset now, Card? nextCard)
    {
        if (proposal.Value == "correct")
        {
            Engine.AddScore(match, proposal.SubjectTeamId, match.ActiveTrial?.Points ?? 3, CreditReason(match,reason), actorId, isResult: true);
        }

        Engine.Close(match, proposal.Value, now);
    }
}

internal sealed class DrawModule() : TeamClueModule("draw", 60, "Disegno indovinato")
{
    public override bool CanCredit(Match match) => !match.TimedOut;
    public override IReadOnlyList<VisibilityRule> Visibility => [.. base.Visibility, Rule("drawing", "all")];
}

internal sealed class LipsModule() : TeamClueModule("lips", 45, "Frase indovinata") { }

internal abstract class ProgressiveModule(string key, int seconds, int responseSeconds) : GameModule(key, seconds, responseSeconds)
{
    public override bool Public => true;
    public override IReadOnlyList<VisibilityRule> Visibility { get; } =
        [Rule("prompt", "all"), Rule("answer", "all", "closed"), Rule("submission", "all")];

    protected virtual int Points(Match match, string teamId) => teamId == match.CurrentTeamId ? match.ActiveTrial?.Points ?? 3 : match.ActiveTrial?.OtherPoints ?? 2;

    public sealed override bool CanCredit(Match match) => false;

    public sealed override void Accept(Match match, Proposal proposal, string actorId, DateTimeOffset now, Card? nextCard) =>
        throw new InvalidOperationException("La risposta è valutata automaticamente.");

    internal void Resolve(Match match, DateTimeOffset now)
    {
        var teamId = match.AnswerTeamId;
        match.Proposal = null;
        match.ResumeTeamIds.Clear();
        if (!match.TimedOut && match.AnswerMatches == true)
        {
            Engine.AddScore(match, teamId, Points(match, teamId), "Risposta corretta", "system", isResult: true);
            Engine.Close(match, "correct", now);
            return;
        }

        // Even a close miss can reveal the solution to the next team.
        match.Submission = "";
        match.AnswerMatches = null;
        match.ResponseTicks = 0;
        var reason = match.TimedOut ? "Tempo di risposta esaurito" : "Risposta errata";
        var before = match.Moves.Count;
        Engine.Penalize(match, teamId, reason, "system");
        match.LastError = match.TimedOut ? null : new(teamId,match.WindowNumber,Points(match,teamId),
            match.Moves.Count==before ? null : match.Moves[^1].Id);
        Engine.SetPhase(match, "feedback", now);
    }
}

internal sealed class QuizModule() : ProgressiveModule("quiz", 30, 25) { }

internal sealed class MorphModule() : ProgressiveModule("morph", 45, 25)
{
    public override IReadOnlyList<VisibilityRule> Visibility => [.. base.Visibility, Rule("frame", "all")];
}

internal sealed class DiscoverModule() : ProgressiveModule("discover", 60, 25)
{
    public override bool Matches(Card card, string submission) => AnswerMatching.Exact(submission, card.Answer);

    public static string[] Board(string solution, int turn, long duration, long remaining, bool solved)
    {
        var phrase = solution.ToUpperInvariant();
        if (solved) return phrase.Split(' ');

        // Same order after suspension, reconnection or restart. Only the server
        // has the phrase and each step uncovers every occurrence of one letter.
        var order = phrase.Where(char.IsLetter).Distinct().ToArray();
        new Random(turn).Shuffle(order);
        var count = (int)(order.Length * (duration - remaining) / duration);
        var visible = order.Take(Math.Min(count, order.Length - 1)).ToHashSet();
        return new string(phrase.Select(c => char.IsLetter(c) && !visible.Contains(c) ? '_' : c).ToArray()).Split(' ');
    }
}
