using System.Globalization;
using System.Text.Json;

namespace MoscoGame.Cards;

// Memory contains compact exclusions, never complete cards. Topics are the assigned
// subset of the plan. Keep them separate from the organiser's topic and instructions.
public sealed record EditorialRequest(string[] Memory, string[] Topics, int PlanCount = 0, int Count = 1,
    int Attempt = 0, string Country = "Italia", int FaceDifficulty = 0)
{
    // Only the updated API can consume independently rated groups. Older servers
    // still require every returned card to match the one requested difficulty.
    public bool ReturnRatings { get; init; }
    // Direct requests have no assigned solutions. Targets are guidance for the
    // writer only. The reviewer never receives them, even on a retry.
    public bool Direct { get; init; }
    public int[]? Targets { get; init; }
    public static int GroupSize(string game) => game switch
    {
        "guillotine"=>12, "person" or "order" or "people"=>4, "words"=>WordRequest.GroupSize,
        "songbook" or "sketch"=>1, _=>MaxCount
    };
    public const int MaxMemory = 2000, MaxSummary = 240, MaxCount = 8, MaxPlan = 120;
    // Allow JSON escaping of the complete history, plus existing per-game metadata.
    public const int MaxJobBytes = 4 * 1024 * 1024;

    private static bool Text(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= MaxSummary &&
        value.Any(char.IsLetterOrDigit) && !value.Contains("://") &&
        !value.Contains("data:", StringComparison.OrdinalIgnoreCase) &&
        !value.Any(c => c is '<' or '>' or '\u2028' or '\u2029' ||
            char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format);

    private static string[]? Parts(string? summary)
    {
        if (!Text(summary)) return null;
        var parts = summary!.Split('|', StringSplitOptions.TrimEntries);
        return parts.Length == 3 && parts.All(p => p.Any(char.IsLetterOrDigit)) ? parts : null;
    }

    public void Validate(string game)
    {
        if (Direct && (PlanCount!=0 || Topics?.Length!=0 || Count>GroupSize(game) || ReturnRatings) ||
            Targets!=null && (!Direct || Targets.Length!=3 || Targets.Any(n=>n<0 || n>Count) || Targets.Sum()!=Count) ||
            ReturnRatings && (game!="guillotine" || Count<=1 || Topics?.Length!=Count) ||
            Country != "Italia" || Attempt is < 0 or > 10000 ||
            Memory is not { Length: <= MaxMemory } || !Memory.All(Text) ||
            Topics is not { Length: <= MaxCount } || Topics.Any(t => Parts(t) == null) ||
            Count < 1 || !Direct && Count > MaxCount || PlanCount is < 0 or > MaxPlan ||
            PlanCount > 0 && (Topics.Length != 0 || Count != 1) ||
            FaceDifficulty is < 0 or > 5 || game != "people" && FaceDifficulty != 0 ||
            !PlanCards.IsTextGame(game) && game is not ("people" or "sketch" or "songbook") ||
            game is ("sketch" or "songbook") && Count != 1)
            throw new InvalidOperationException("Parametri editoriali non validi.");
    }

    // A quiz fact and its inverse represent the same connection. For music an
    // identically titled song by another artist is a separate work.
    private static string Identity(string game, string subject, string answer)
    {
        var a = PersonSheet.Key(subject);
        var b = PersonSheet.Key(answer);
        return game switch
        {
            "quiz" => string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a,
            "songbook" => a + "|" + b,
            _ => b
        };
    }

    // A partially useful plan is preferable to inventing more subjects for a narrow topic.
    // Reuse at the API boundary, where the PC connector is untrusted.
    public string[] ReadPlan(JsonElement card, string game = "")
    {
        if (PlanCount is < 1 or > MaxPlan || card.ValueKind != JsonValueKind.Object ||
            card.EnumerateObject().Count() != 1 || !card.TryGetProperty("topics", out var topics) ||
            topics.ValueKind != JsonValueKind.Array || topics.GetArrayLength() > PlanCount)
            throw new InvalidOperationException("Piano editoriale non valido.");

        var known = new HashSet<string>();
        // Older and imported quizzes have only a prompt and an answer. Require
        // both the other entity and the relation, never just a shared answer.
        var oldQuestions = new Dictionary<string, List<string>>();
        foreach (var entry in Memory)
        {
            if (Parts(entry) is {} p) known.Add(Identity(game, p[0], p[2]));
            else if (game == "quiz" && entry.Split('|', StringSplitOptions.TrimEntries) is [var prompt, var solution])
            {
                var key = PersonSheet.Key(solution);
                if (!oldQuestions.TryGetValue(key, out var questions)) oldQuestions[key] = questions = [];
                questions.Add(" " + CardValidation.Normalize(prompt) + " ");
            }
            else known.Add(PersonSheet.Key(entry));
        }
        bool AlreadyAsked(string solution, string other, string relation)
        {
            if (!oldQuestions.TryGetValue(PersonSheet.Key(solution), out var questions)) return false;
            var subject = " " + CardValidation.Normalize(other) + " ";
            var fact = CardValidation.Normalize(relation);
            return fact.Length >= 4 && questions.Any(q => q.Contains(subject) && q.Contains(" " + fact + " "));
        }
        var result = new List<string>();
        var answers = new HashSet<string>();
        foreach (var item in topics.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || Parts(item.GetString()) is not {} p) continue;
            var summary = string.Join(" | ", p);
            var key = PersonSheet.Key(p[2]);
            if (summary.Length > MaxSummary || p[2].Length > (game switch
                { "people" or "sketch" => 80, "songbook" => 100, _ => 160 }) ||
                known.Contains(key) || AlreadyAsked(p[0], p[2], p[1]) || AlreadyAsked(p[2], p[0], p[1]) ||
                !known.Add(Identity(game, p[0], p[2])) ||
                game != "songbook" && !answers.Add(key)) continue;
            result.Add(summary);
        }
        return result.ToArray();
    }

    public bool Allows(string game, string answer, string? artist = null)
    {
        if (Topics.Length == 0) return true;
        var key = PersonSheet.Key(answer);
        return Topics.Any(topic => Parts(topic) is {} p && PersonSheet.Key(p[2]) == key &&
            (game != "songbook" || artist != null && PersonSheet.Key(p[0]) == PersonSheet.Key(artist)));
    }
}
