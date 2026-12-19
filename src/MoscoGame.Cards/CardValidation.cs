using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MoscoGame.Core;

namespace MoscoGame.Cards;

internal static class CardValidation
{
    internal const int MaximumCardBytes = 1024 * 1024;
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 16
    };

    internal static Card ReadCard(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidOperationException("Inserisci una carta JSON.");
        if (Encoding.UTF8.GetByteCount(json) > MaximumCardBytes)
            throw new InvalidOperationException("La carta JSON supera 1 MiB.");

        try
        {
            return JsonSerializer.Deserialize<Card>(json, JsonOptions) ??
                throw new InvalidOperationException("La carta JSON è vuota.");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("La carta JSON ha un formato non valido.");
        }
    }

    internal static Card Validate(Card input, bool generated = false)
    {
        var game = Game(input.Game);
        T Check<T>(string rule, Func<T> validate)
        {
            try { return validate(); }
            catch (InvalidOperationException) when (generated) { throw new CardRuleException(rule); }
        }
        InvalidOperationException Error(string rule, string message) =>
            generated ? new CardRuleException(rule) : new InvalidOperationException(message);

        var prompt = Check("prompt", () => Clean(input.Prompt, 500, "testo"));
        var answer = Check("answer", () => Clean(input.Answer, 160, "risposta"));
        var explanation = Check("explanation", () => Clean(input.Explanation, 1000, "spiegazione"));
        List<string> forbidden;
        try { forbidden = Check("forbidden", () => CleanList(input.Forbidden, 5, 64, "parole vietate")); }
        catch (InvalidOperationException ex) when (game == "words")
        { throw new WordValidationException(new(1, "terms"), ex.Message); }
        var variants = Check("variants", () => CleanList(input.Variants, 12, 160, "varianti", generated));
        if (input.Frames is { Count: > 0 })
            throw new InvalidOperationException("Non è possibile importare fotogrammi nelle carte.");
        var items = Check("items", () => CleanList(input.Items, 5, game == "person" ? 240 : 100, "elementi"));

        if (game is "words" or "draw" or "mime")
        {
            if (answer.Length == 0)
                answer = Clean(prompt, 160, "soggetto");
            if (prompt.Length == 0)
                prompt = answer;
            if (Normalize(prompt) != Normalize(answer))
                throw Error("subject", "Per questa prova testo e risposta devono indicare lo stesso soggetto.");
        }

        if (game == "guillotine") prompt = PartyGameRules.GuillotinePrompt;
        if (game == "person") prompt = PartyGameRules.PersonPrompt;
        if (game == "order" && answer.Length == 0) answer = PartyGameRules.OrderAnswer(items);

        if (Normalize(answer).Length == 0) throw Error("answer", "Inserisci una risposta.");
        if (game == "lips")
        {
            answer = answer.Normalize();
            if (!PuzzleFormat.IsValidLips(answer) || prompt.Length != 0)
                throw Error("lips", "Per Lettura delle labbra inserisci solo la frase in answer (1–6 parole, massimo 48 caratteri) e lascia prompt vuoto.");
        }
        else if (Normalize(prompt).Length == 0)
            throw Error("prompt", "Inserisci il testo della carta.");

        if (game == "discover")
        {
            answer = answer.Normalize();
            if (variants.Count != 0)
                throw Error("discover", "Scova la parola richiede una soluzione esatta, senza varianti.");
            if (!PuzzleFormat.IsValidDiscover(prompt, answer))
                throw Error("discover", "Per Scova la parola usa un indizio di massimo 60 caratteri e una frase di 3–9 parole, fino a 12 caratteri ciascuna e 55 in tutto, senza anticiparla nell’indizio.");
        }

        if (game == "quiz")
        {
            var publicText = Normalize(prompt);
            var endOfQuestion = prompt.LastIndexOf('?');
            var trailingText = endOfQuestion >= 0 ? Normalize(prompt[(endOfQuestion + 1)..]) : "";
            foreach (var solution in variants.Prepend(answer))
            {
                var normalized = Normalize(solution);
                // A quiz may mention its answer in context, for example as one candidate in a logic puzzle.
                if (normalized == publicText || ContainsPhrase(trailingText, normalized) ||
                    ContainsPhrase(publicText, $"risposta {normalized}") ||
                    ContainsPhrase(publicText, $"soluzione {normalized}") ||
                    ContainsPhrase(publicText, $"risposta e {normalized}") ||
                    ContainsPhrase(publicText, $"soluzione e {normalized}"))
                    throw Error("reveal", "Il testo pubblico della carta contiene la soluzione.");
            }
        }

        if (game == "words")
        {
            if (forbidden.Count != 5)
                throw new WordValidationException(new(1, "terms"), "Servono cinque parole vietate distinte.");
            var target = Normalize(answer);
            if (forbidden.Select(Normalize).Any(word =>
                    ContainsPhrase(word, target) || ContainsPhrase(target, word) || SameInflection(word, target)))
                throw new WordValidationException(new(1, "reveal"), "Il soggetto non può comparire fra le parole vietate.");
        }
        else if (forbidden.Count != 0)
        {
            throw Error("forbidden", "Le parole vietate appartengono solo alla prova Parole vietate.");
        }

        var result = new Card
        {
            Id = input.Id ?? "",
            Game = game,
            Prompt = prompt,
            Answer = answer,
            Explanation = explanation,
            Forbidden = forbidden,
            Variants = variants.Where(variant => Normalize(variant) != Normalize(answer)).ToList(),
            Items = items
        };
        try { PartyGameRules.Validate(result); }
        catch (InvalidOperationException ex) when (generated)
        {
            throw new CardRuleException(ex.Message switch
            {
                "Un indizio rivela la soluzione." => "reveal",
                "Il criterio non deve elencare tutti gli elementi." => "criterion",
                _ => game
            });
        }
        return result;
    }

    internal static string Game(string? game) => game?.Trim().ToLowerInvariant() switch
    {
        "quiz" => "quiz",
        "words" => "words",
        "draw" => "draw",
        "morph" => throw new InvalidOperationException("Per il Morphing usa le foto approvate in Personaggi."),
        "lips" => "lips",
        "discover" => "discover",
        "guillotine" => "guillotine",
        "mime" => "mime",
        "person" => "person",
        "order" => "order",
        _ => throw new InvalidOperationException("Tipo di prova sconosciuto.")
    };

    internal static string Fingerprint(Card card)
    {
        var content = card.Game == "quiz" ? card.Prompt : card.Game == "order" ? PartyGameRules.OrderKey(card) : card.Answer;
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{card.Game}:{Normalize(content)}")));
    }

    internal static string Normalize(string value)
    {
        var normalized = new StringBuilder(value.Length);
        foreach (var character in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
                continue;
            normalized.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        }
        return string.Join(' ', normalized.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    internal static string Clean(string? value, int maximum, string field)
    {
        var input = value?.Trim() ?? "";
        if (input.Length > maximum || input.Any(character =>
                char.IsControl(character) && character != '\n' && character != '\r' && character != '\t'))
            throw new InvalidOperationException($"Il campo {field} contiene caratteri non validi o supera {maximum} caratteri.");
        return string.Join(' ', input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static List<string> CleanList(IEnumerable<string>? items, int maximum, int length, string field, bool mergeAliases = false)
    {
        var values = (items ?? []).Select(value => Clean(value, length, field)).ToList();
        if (values.Count > maximum)
            throw new InvalidOperationException($"Il campo {field} accetta al massimo {maximum} elementi.");
        // Enforce raw count, length and character limits before removing redundant AI synonyms.
        if (mergeAliases) values = values.DistinctBy(Normalize).ToList();
        if (values.Any(value => Normalize(value).Length == 0) ||
            values.Select(Normalize).Distinct(StringComparer.Ordinal).Count() != values.Count)
            throw new InvalidOperationException($"Il campo {field} contiene elementi vuoti o ripetuti.");

        return values;
    }

    private static bool ContainsPhrase(string text, string phrase) =>
        $" {text} ".Contains($" {phrase} ", StringComparison.Ordinal);

    private static bool SameInflection(string left, string right) =>
        left.Length >= 4 && left.Length == right.Length && !left.Contains(' ') && !right.Contains(' ') &&
        "aeiou".Contains(left[^1]) && "aeiou".Contains(right[^1]) && left[..^1] == right[..^1];
}
