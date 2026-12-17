namespace MoscoGame.Core;

public static class PartyGameRules
{
    public static int RevealCount(int count, long initial, long remaining)
    {
        if (count <= 0) return 0;
        if (initial <= 0) return 1;
        var elapsed = Math.Clamp(initial - remaining, 0, initial);
        return (int)Math.Min(count, 1 + elapsed * count / initial);
    }

    public const string GuillotinePrompt = "Trova la parola che collega i cinque indizi.";
    private static IEnumerable<string> Solutions(string answer, IEnumerable<string> variants, bool person)
    {
        var solutions = variants.Prepend(answer).Select(AnswerMatching.Normalize).Where(s => s.Length > 0);
        return person ? solutions.Concat(AnswerMatching.Normalize(answer).Split(' ').Where(s => s.Length >= 4)) : solutions;
    }

    private static bool ContainsSolution(string normalized, string solution) =>
        (" " + normalized + " ").Contains(" " + solution + " ", StringComparison.Ordinal);

    public static bool RevealsPerson(string clue, string answer, IEnumerable<string> aliases)
    {
        var text = AnswerMatching.Normalize(clue);
        return Solutions(answer, aliases, true).Any(s => ContainsSolution(text, s));
    }

    public const string SongPrompt = "Qual è il titolo del brano?";
    public const string PersonPrompt = "Chi è il personaggio?";
    public const string ZoomPrompt = "Che cosa stai osservando?";

    public static string OrderAnswer(IEnumerable<string> items) => string.Join(" → ", items);
    public static string OrderKey(Card card) => string.Join(" | ",
        card.Items.Select(AnswerMatching.Normalize).OrderBy(s => s, StringComparer.Ordinal));

    public static PhotoCredit ValidateCredit(PhotoCredit credit)
    {
        static bool Safe(string? s, int max) => !string.IsNullOrWhiteSpace(s) && s.Length <= max
            && !s.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)
            && !s.Contains('<') && !s.Contains('>') && !s.Contains("://");
        if (credit.PageId <= 0 || !Safe(credit.Title,200) || !Safe(credit.Author,200)
            || credit.License is not ("CC0" or "Public domain" or "CC BY 4.0" or "CC BY-SA 4.0" or "CC BY 3.0" or "CC BY-SA 3.0"))
            throw new InvalidOperationException("Attribuzione Wikimedia non valida o licenza non supportata.");
        return credit;
    }

    public static void Validate(Card card)
    {
        if (card.SongFacts is {} facts && (card.Game is not ("music" or "person") || facts.Length is <1 or >3 ||
            facts.Any(f => string.IsNullOrWhiteSpace(f) || f.Length>240 || f.Any(char.IsControl)))) throw Invalid();
        if (card.PhotoCredit != null)
        {
            if (card.Game != "zoom") throw Invalid();
            ValidateCredit(card.PhotoCredit);
        }
        if (card.Items is null || card.Items.Count > 5 || card.Items.Any(s => string.IsNullOrWhiteSpace(s)
            || s.Length > (card.Game == "person" ? 240 : 100) || s.Any(char.IsControl))) throw Invalid();
        if (card.Game is "guillotine" or "person" or "order" or "mime" or "zoom")
        {
            if (card.Forbidden.Count != 0 || card.Items.Append(card.Prompt).Append(card.Answer)
                .Append(card.Explanation).Concat(card.Variants).Any(s => s.Contains("://")
                    || s.Contains("data:", StringComparison.OrdinalIgnoreCase) || s.Contains('<') || s.Contains('>')
                    || s.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)))
                throw Invalid();
        }
        var items = card.Items.Select(AnswerMatching.Normalize).ToArray();
        if (items.Any(string.IsNullOrWhiteSpace) || items.Distinct(StringComparer.Ordinal).Count() != items.Length)
            throw Invalid();
        switch (card.Game)
        {
            case "guillotine":
            case "person":
                var song = card.SongFacts!=null;
                var prompt = song ? SongPrompt : card.Game=="person" ? PersonPrompt : GuillotinePrompt;
                if (items.Length != 5 || card.Prompt != prompt || string.IsNullOrWhiteSpace(card.Explanation)
                    || (card.Game == "guillotine" && card.Items.Any(s => s.Length > 40 || s.Any(char.IsWhiteSpace))))
                    throw Invalid();
                foreach (var solution in Solutions(card.Answer, card.Variants, card.Game == "person" && !song))
                    if (items.Append(AnswerMatching.Normalize(card.Prompt)).Any(s => ContainsSolution(s, solution)))
                        throw new InvalidOperationException("Un indizio rivela la soluzione.");
                break;
            case "order":
                if (items.Length != 4 || card.Items.Any(s => s.Length > 32) || card.Variants.Count != 0
                    || card.Answer != OrderAnswer(card.Items) || string.IsNullOrWhiteSpace(card.Prompt)
                    || string.IsNullOrWhiteSpace(card.Explanation)) throw Invalid();
                if (items.All(s => (" " + AnswerMatching.Normalize(card.Prompt) + " ").Contains(" " + s + " ", StringComparison.Ordinal)))
                    throw new InvalidOperationException("Il criterio non deve elencare tutti gli elementi.");
                break;
            case "mime":
                if (items.Length != 0 || AnswerMatching.Normalize(card.Prompt) != AnswerMatching.Normalize(card.Answer))
                    throw Invalid();
                break;
            case "zoom":
                if (items.Length != 0 || card.Frames.Count is < 4 or > 12
                    || card.Frames.Distinct(StringComparer.Ordinal).Count() < 3
                    || !card.Frames.All(f => f != null && f.StartsWith("data:image/png;base64,", StringComparison.Ordinal))
                    || card.Prompt != ZoomPrompt) throw Invalid();
                if ((" " + AnswerMatching.Normalize(card.Prompt) + " ").Contains(" " + AnswerMatching.Normalize(card.Answer) + " ", StringComparison.Ordinal))
                    throw Invalid();
                break;
            default:
                if (items.Length != 0) throw Invalid();
                break;
        }
    }

    private static InvalidOperationException Invalid() => new("Gli elementi della carta non rispettano le regole della prova.");
}

internal sealed class GuillotineModule() : ProgressiveModule("guillotine", 60, 15)
{
    public override IReadOnlyList<Card> Catalog => PartyCatalog.For(Key);
}
internal sealed class ZoomModule() : ProgressiveModule("zoom", 30, 12)
{
    public override IReadOnlyList<VisibilityRule> Visibility => [.. base.Visibility, Rule("frame", "all")];
}
internal sealed class MimeModule() : TeamClueModule("mime", 60, "Mimo indovinato")
{
    public override IReadOnlyList<Card> Catalog => PartyCatalog.For(Key);
}
internal sealed class PersonModule() : ProgressiveModule("person", 50, 12)
{
    public override IReadOnlyList<Card> Catalog => PartyCatalog.For(Key);
    public override bool Matches(Card card, string submission) => card.SongFacts==null
        ? base.Matches(card, submission) : MusicModule.MatchesTitle(card, submission);
    public override bool CanCredit(Match match) =>
        base.CanCredit(match) && (match.Card?.SongFacts==null || match.AnswerMatches==true);
    protected override int Points(Match match, string teamId) =>
        6 - PartyGameRules.RevealCount(5, match.InitialTotalTicks, match.TotalTicks);
}

// A reusable round type: every official submits once, independently, while the
// shared clock runs. No grading or scores are observable until the round closes.
internal abstract class SimultaneousModule(string key, int seconds) : GameModule(key, seconds, 10)
{
    public override bool Public => true;
    public override IReadOnlyList<VisibilityRule> Visibility { get; } =
        [Rule("prompt", "all"), Rule("answer", "all", "closed")];
    public abstract void Prepare(Match match);
    public abstract string ValidateSubmission(Match match, string value);
    public abstract bool Correct(Match match, string value);
    public override void Accept(Match match, Proposal proposal, string actorId, DateTimeOffset now, Card? nextCard) =>
        throw new InvalidOperationException("La prova simultanea è valutata automaticamente.");
}
internal sealed class OrderModule() : SimultaneousModule("order", 45)
{
    public override IReadOnlyList<Card> Catalog => PartyCatalog.For(Key);
    public override void Prepare(Match match)
    {
        var items = match.Card!.Items.ToArray();
        // Uniform random permutation among those that do not reveal the solution.
        do
        {
            for (var i = items.Length - 1; i > 0; i--)
            {
                var j = System.Security.Cryptography.RandomNumberGenerator.GetInt32(i + 1);
                (items[i], items[j]) = (items[j], items[i]);
            }
        } while (items.SequenceEqual(match.Card.Items));
        match.OrderOptions = [.. items];
    }

    public override string ValidateSubmission(Match match, string value)
    {
        var n = match.OrderOptions.Count;
        if (n != 4 || value.Length != n * 2 - 1)
            throw new InvalidOperationException("Seleziona tutti gli elementi, una sola volta.");
        var ids = value.Split(',');
        if (ids.Length != n || ids.Any(s => s.Length != 1 || s[0] < '1' || s[0] > '0' + n)
            || ids.Distinct(StringComparer.Ordinal).Count() != n)
            throw new InvalidOperationException("L'ordine non è una permutazione valida.");
        return value;
    }
    public override bool Correct(Match match, string value) =>
        value.Split(',').Select(s => match.OrderOptions[s[0] - '1']).SequenceEqual(match.Card!.Items);
}

public static partial class Engine
{
    private static void SubmitSimultaneous(Match match, SimultaneousModule module, string teamId, string value, DateTimeOffset now)
    {
        Require(match.Phase == "playing" && teamId.Length > 0 && !match.SimultaneousAnswers.ContainsKey(teamId),
            "Risposta già inviata o prova chiusa.");
        match.SimultaneousAnswers.Add(teamId, module.ValidateSubmission(match, value));
        if (match.SimultaneousAnswers.Count == match.Teams.Count) FinishSimultaneous(match, module, now);
    }

    private static void FinishSimultaneous(Match match, SimultaneousModule module, DateTimeOffset now)
    {
        var anyCorrect = false;
        foreach (var team in match.Teams)
            if (match.SimultaneousAnswers.TryGetValue(team.Id, out var value) && module.Correct(match, value))
            {
                AddScore(match, team.Id, 3, "Ordine esatto", "system", isResult: true);
                anyCorrect = true;
            }
        Close(match, anyCorrect ? "correct" : match.SimultaneousAnswers.Count == 0 ? "timeout" : "wrong", now);
    }

    private static List<SimultaneousResult> ProjectSimultaneous(Match match, SimultaneousModule module) =>
        match.Teams.Select(team => match.SimultaneousAnswers.TryGetValue(team.Id, out var value)
            ? new SimultaneousResult(team.Id, true, module.Correct(match, value))
            : new SimultaneousResult(team.Id, false, false)).ToList();
}
