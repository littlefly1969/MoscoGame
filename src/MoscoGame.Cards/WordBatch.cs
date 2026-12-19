using System.Text.Json;
using MoscoGame.Core;

namespace MoscoGame.Cards;

// Only archive requests can accept a partial delivery. Standalone decks stay atomic.
public sealed record WordRequest(int Count, string[] Exclude)
{
    public const int GroupSize = 6;

    public void Validate()
    {
        if (Count is < 1 or > GroupSize || Exclude is not {Length: <= 200} ||
            Exclude.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 160 || s.Any(char.IsControl)))
            throw new InvalidOperationException("Parametri del lotto di parole non validi.");
    }
}

// Positions are local to the reply. Never include a solution or a provider message.
public sealed record WordIssue(int Position, string Rule)
{
    private string? Detail => Rule switch
    {
        "group" => "formato del gruppo non valido",
        "format" => "controlla tipo, soggetto e campi della carta",
        "terms" => "servono cinque termini distinti, non vuoti, di massimo 64 caratteri",
        "reveal" => "un termine vietato rivela il soggetto o una sua parte",
        "duplicate" => "soggetto già presente nel gruppo o nell’archivio",
        _ => null
    };

    public bool IsValid() => Detail != null && (Rule == "group" ? Position == 0 : Position is >= 1 and <= 8);
    public string Describe() => Position == 0 ? Detail! : $"Carta {Position} del gruppo · {Detail}";
}

public sealed class WordValidationException(WordIssue issue, string? message = null)
    : InvalidOperationException(message ?? issue.Describe())
{
    public WordIssue Issue { get; } = issue;
}

public sealed record WordBatch(List<Card> Cards, List<WordIssue> Skipped)
{
    public static WordBatch Inspect(string raw, WordRequest request)
    {
        request.Validate();
        var cards = new List<Card>();
        var skipped = new List<WordIssue>();
        var seen = request.Exclude.Select(PersonSheet.Key).ToHashSet(StringComparer.Ordinal);

        int position = 0;
        foreach (var item in PlanCards.WordItems(raw))
        {
            position++;
            try
            {
                var card = PlanCards.Parse("words", item);
                if (seen.Add(PersonSheet.Key(card.Answer))) cards.Add(card);
                else skipped.Add(new(position, "duplicate"));
            }
            catch (WordValidationException e) { skipped.Add(e.Issue with { Position = position }); }
            catch (InvalidOperationException) { skipped.Add(new(position, "format")); }
        }

        return new(cards, skipped);
    }

    public List<Card> RequireCards() => Cards.Count != 0 ? Cards : throw new WordValidationException(Skipped[0]);
}
