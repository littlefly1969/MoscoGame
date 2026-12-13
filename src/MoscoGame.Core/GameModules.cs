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

    public override int Passes => 2;
    public override IReadOnlyList<Card> Catalog => Cards;
    public override IReadOnlyList<VisibilityRule> Visibility { get; } =
    [
        Rule("prompt", "executor"), Rule("prompt", "all", "closed"),
        Rule("answer", "executor"), Rule("answer", "all", "closed"),
        Rule("forbidden", "executor"), Rule("forbidden", "opponents"), Rule("forbidden", "all", "closed"),
        Rule("submission", "all"),
    ];

    public override void Accept(Match match, Proposal proposal, string actorId, DateTimeOffset now, Card? nextCard)
    {
        var selected = Engine.SelectNextWord(match, nextCard);
        var correct = proposal.Value == "correct";
        Engine.AddScore(match, proposal.SubjectTeamId, correct ? 1 : -1,
            correct ? "Parola indovinata" : "Violazione concordata", actorId, isResult: true);
        Engine.NextWord(match, now, selected);
    }
}

internal sealed class DrawModule() : GameModule("draw", 90, 10)
{
    private static readonly Card[] Cards = CatalogContent.Drawings.Select((answer, index) => new Card
    {
        Id = $"disegno-{index + 1:D2}",
        Game = "draw",
        Answer = answer,
    }).ToArray();

    public override IReadOnlyList<Card> Catalog => Cards;
    public override IReadOnlyList<VisibilityRule> Visibility { get; } =
    [
        Rule("prompt", "executor"), Rule("prompt", "all", "closed"),
        Rule("answer", "executor"), Rule("answer", "all", "closed"),
        Rule("drawing", "all"), Rule("submission", "all"),
    ];

    public override void Accept(Match match, Proposal proposal, string actorId, DateTimeOffset now, Card? nextCard)
    {
        if (proposal.Value == "correct")
        {
            Engine.AddScore(match, proposal.SubjectTeamId, 3, "Disegno indovinato", actorId, isResult: true);
        }

        Engine.Close(match, proposal.Value, now);
    }
}

internal abstract class ProgressiveModule(string key, int seconds, int responseSeconds) : GameModule(key, seconds, responseSeconds)
{
    public override bool Public => true;
    public override IReadOnlyList<VisibilityRule> Visibility { get; } =
        [Rule("prompt", "all"), Rule("answer", "all", "closed"), Rule("submission", "all")];

    public override void Accept(Match match, Proposal proposal, string actorId, DateTimeOffset now, Card? nextCard)
    {
        if (proposal.Value == "correct")
        {
            var points = proposal.SubjectTeamId == match.CurrentTeamId ? 3 : 2;
            Engine.AddScore(match, proposal.SubjectTeamId, points, "Risposta corretta concordata", actorId, isResult: true);
            Engine.Close(match, "correct", now);
            return;
        }

        var reason = match.TimedOut ? "Tempo di risposta esaurito" : "Risposta errata concordata";
        Engine.AddScore(match, proposal.SubjectTeamId, -1, reason, actorId, isResult: true);
        match.SkippedTeamId = match.Skip ? proposal.SubjectTeamId : "";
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

internal sealed class MorphModule() : ProgressiveModule("morph", 14, 8)
{
    public override IReadOnlyList<VisibilityRule> Visibility => [.. base.Visibility, Rule("frame", "all")];
}
