namespace MoscoGame.Core;

internal abstract class GameModule(string key, int seconds, int responseSeconds)
{
    public string Key { get; } = key;
    public int Seconds { get; } = seconds;
    public int ResponseSeconds { get; } = responseSeconds;
    public virtual int Passes => 0;
    public virtual bool Public => false;
    public virtual IReadOnlyList<Card> Catalog => [];

    public abstract void Accept(Match match, Proposal proposal, string actorId, DateTimeOffset now, Card? nextCard);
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

    public override void Accept(Match match, Proposal proposal, string actorId, DateTimeOffset now, Card? nextCard)
    {
        var correct = proposal.Value == "correct";
        Engine.AddScore(match, proposal.SubjectTeamId, correct ? 1 : -1,
            correct ? "Parola indovinata" : "Violazione concordata", actorId, isResult: true);
        Engine.NextWord(match, now, nextCard);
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

internal sealed class MorphModule() : ProgressiveModule("morph", 14, 8);
