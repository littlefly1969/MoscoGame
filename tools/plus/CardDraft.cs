using System.Text.Json;
using MoscoGame.Cards;
using MoscoGame.Core;

namespace MoscoGame.Plus;

internal static class CardDraft
{
    internal static async Task<Card> GenerateAsync(OpenAiPlan openAi, OpenAiPlan.Session session, string model,
        string game, string topic, JsonSerializerOptions json, CancellationToken ct)
    {
        var candidate = await openAi.CompleteAsync(session, model, CardPrompts.GenerationPrompt(game),
            JsonSerializer.Serialize(new { game, topic }), ct);
        var card = CardService.ParseImport(candidate);
        if (card.Game != game || (game is "quiz" or "draw" && string.IsNullOrWhiteSpace(card.Explanation)))
            throw new InvalidOperationException("La carta non corrisponde alla prova o manca la spiegazione.");

        var review = await openAi.CompleteAsync(session, model, CardPrompts.ReviewPrompt(game), JsonSerializer.Serialize(new { topic, card }, json), ct);
        using var result = JsonDocument.Parse(review, new JsonDocumentOptions { MaxDepth = 8 });
        if (result.RootElement.ValueKind != JsonValueKind.Object ||
            !result.RootElement.TryGetProperty("valid", out var accepted) || accepted.ValueKind != JsonValueKind.True)
            throw new InvalidOperationException("La revisione automatica ha respinto la carta.");
        return card;
    }
}
