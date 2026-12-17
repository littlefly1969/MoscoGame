namespace MoscoGame.Core;

internal abstract class GameModule(string key, int seconds, int responseSeconds)
{
    public string Key { get; } = key;
    public int Seconds { get; } = seconds;
    public int ResponseSeconds { get; } = responseSeconds;
    public virtual int Passes => 0;
    public virtual bool Public => false;
    public virtual IReadOnlyList<Card> Catalog => [];
    public abstract IReadOnlyList<VisibilityRule> Visibility { get; }
    public virtual bool Matches(Card card, string submission) =>
        AnswerMatching.Matches(submission, card.Variants.Prepend(card.Answer));

    public virtual bool CanCredit(Match match) => !string.IsNullOrWhiteSpace(match.Submission) && !match.TimedOut;

    public abstract void Accept(Match match, Proposal proposal, string actorId, DateTimeOffset now, Card? nextCard);

    protected static VisibilityRule Rule(string content, string audience, string phase = "*") =>
        new() { Content = content, Audience = audience, Phase = phase };
}

internal sealed class WordsModule() : GameModule("words", 60, 10)
{
    private static readonly Card[] Cards = CatalogContent.Words.Select((content, index) => new Card
    {
        Id = $"parole-{index + 1:D2}",
        Game = "words",
        Answer = content.Answer,
        Forbidden = [.. content.Forbidden],
    }).ToArray();

    public const int DefaultPasses = 3;
    public override int Passes => DefaultPasses;
    // The executor reports an oral answer. Only an opposing official can confirm it.
    public override bool CanCredit(Match match) => !match.TimedOut;
    public override IReadOnlyList<Card> Catalog => Cards;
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
        Engine.AddScore(match, proposal.SubjectTeamId, correct ? 1 : -1,
            correct ? "Parola indovinata" : "Violazione concordata", actorId, isResult: true);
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
            Engine.AddScore(match, proposal.SubjectTeamId, 3, reason, actorId, isResult: true);
        }

        Engine.Close(match, proposal.Value, now);
    }
}

internal sealed class DrawModule() : TeamClueModule("draw", 90, "Disegno indovinato")
{
    private static readonly Card[] Cards = CatalogContent.Drawings.Select((answer, index) => new Card
    {
        Id = $"disegno-{index + 1:D2}",
        Game = "draw",
        Answer = answer,
    }).ToArray();

    public override IReadOnlyList<Card> Catalog => Cards;
    public override IReadOnlyList<VisibilityRule> Visibility => [.. base.Visibility, Rule("drawing", "all")];
}

internal sealed class LipsModule() : TeamClueModule("lips", 60, "Frase indovinata")
{
    public override IReadOnlyList<Card> Catalog { get; } = StarterPuzzles.LipCards.Select((content, index) => new Card
    {
        Id = $"labbra-{index + 1:D2}",
        Game = "lips",
        Answer = content.Answer,
    }).ToArray();
}

internal abstract class ProgressiveModule(string key, int seconds, int responseSeconds) : GameModule(key, seconds, responseSeconds)
{
    public override bool Public => true;
    public override IReadOnlyList<VisibilityRule> Visibility { get; } =
        [Rule("prompt", "all"), Rule("answer", "all", "closed"), Rule("submission", "all")];

    protected virtual int Points(Match match, string teamId) => teamId == match.CurrentTeamId ? 3 : 2;

    public override void Accept(Match match, Proposal proposal, string actorId, DateTimeOffset now, Card? nextCard)
    {
        if (proposal.Value == "correct")
        {
            var points = Points(match, proposal.SubjectTeamId);
            Engine.AddScore(match, proposal.SubjectTeamId, points, "Risposta corretta concordata", actorId, isResult: true);
            Engine.Close(match, "correct", now);
            return;
        }

        var reason = match.TimedOut ? "Tempo di risposta esaurito" : "Risposta errata concordata";
        Engine.Penalize(match, proposal.SubjectTeamId, reason, actorId);
        match.ResumeTeamIds.Clear();
        Engine.SetPhase(match, "ready", now);
    }
}

internal sealed class QuizModule() : ProgressiveModule("quiz", 30, 12)
{
    private static readonly Card[] Cards = CatalogContent.Quiz.Select((content, index) => new Card
    {
        Id = $"domanda-{index + 1:D2}",
        Game = "quiz",
        Prompt = content.Prompt,
        Answer = content.Answer,
        Variants = [.. content.Variants],
    }).ToArray();

    public override IReadOnlyList<Card> Catalog => Cards;
}

internal sealed class MorphModule() : ProgressiveModule("morph", 30, 8)
{
    public override IReadOnlyList<VisibilityRule> Visibility => [.. base.Visibility, Rule("frame", "all")];
}

internal sealed class DiscoverModule() : ProgressiveModule("discover", 60, 20)
{
    public override IReadOnlyList<Card> Catalog { get; } = StarterPuzzles.DiscoverCards.Select((content, index) => new Card
    {
        Id = $"scova-{index + 1:D2}",
        Game = "discover",
        Prompt = content.Prompt,
        Answer = content.Answer,
    }).ToArray();

    public override bool Matches(Card card, string submission) => AnswerMatching.Exact(submission, card.Answer);
    public override bool CanCredit(Match match) => base.CanCredit(match) && match.AnswerMatches == true;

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
