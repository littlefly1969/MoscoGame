using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MoscoGame.Core;

namespace MoscoGame.Cards;

internal sealed class AiDeckProvider(HttpClient http)
{
    internal const string PromptVersion = "2";
    private const int MaximumResponseBytes = 64 * 1024;
    private readonly bool enabled = string.Equals(
        Environment.GetEnvironmentVariable("MOSCO_AI_ENABLED"), "true", StringComparison.OrdinalIgnoreCase);
    private readonly Uri? endpoint = ReadEndpoint();
    private readonly string model = Environment.GetEnvironmentVariable("MOSCO_AI_MODEL")?.Trim() ?? "";
    private readonly string? apiKey = Environment.GetEnvironmentVariable("MOSCO_AI_API_KEY")?.Trim();
    private readonly int maximumDailyRequests = ReadLimit("MOSCO_AI_DAILY_REQUESTS", 40, 2, 1000);
    private readonly int timeout = ReadLimit("MOSCO_AI_TIMEOUT_SECONDS", 15, 2, 45);
    private readonly SemaphoreSlim capacity = new(ReadLimit("MOSCO_AI_PARALLEL_REQUESTS", 2, 1, 8));
    private readonly object quotaLock = new();
    private DateOnly quotaDate;
    private int usedRequests;

    internal async Task<Generation> GenerateAsync(string game, string topic, int? difficulty, CancellationToken ct)
    {
        if (!enabled)
            throw new InvalidOperationException("La generazione AI è disattivata.");
        if (endpoint == null || model.Length is 0 or > 200)
            throw new InvalidOperationException("Configura un endpoint HTTPS e un modello per la generazione AI.");
        if (game == "morph")
            throw new InvalidOperationException("La trasformazione richiede fotogrammi pronti. Scegli un volto in archivio o importa una sequenza PNG.");

        if (!await capacity.WaitAsync(0, ct))
            throw new InvalidOperationException("La generazione AI è già occupata. Usa il catalogo o riprova.");

        try
        {
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutSource.CancelAfter(TimeSpan.FromSeconds(timeout));
            var token = timeoutSource.Token;
            if (game is "guillotine" or "person" or "mime" or "order" or "zoom")
            {
                string Input(string? draft) => JsonSerializer.Serialize(new { game, topic, difficulty = difficulty ?? 2,
                    audience = "famiglia", adultsOnly = false, explicitContent = false,
                    instructions = PlanCards.DefaultInstructions(game), draft });
                var (draft, firstUsage) = await RequestAsync(PlanCards.GenerationPrompt(game), Input(null), token);
                var (review, secondUsage) = await RequestAsync(PlanCards.ReviewPrompt(game), Input(draft), token);
                using var reviewed = JsonDocument.Parse(review, new JsonDocumentOptions { MaxDepth = 12 });
                var root = reviewed.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("valid", out var accepted)
                    || accepted.ValueKind != JsonValueKind.True || !root.TryGetProperty("card", out var complete))
                    throw new InvalidOperationException("La revisione automatica ha respinto la carta AI.");
                var result = PlanCards.Parse(game, complete.GetRawText());
                return new Generation(result, endpoint.Host, model, MergeUsage(firstUsage, secondUsage));
            }
            var input = JsonSerializer.Serialize(new { game, topic, difficulty, language = "it", audience = "famiglia" });
            var (candidate, generationUsage) = await RequestAsync(CardPrompts.GenerationPrompt(game), input, token);
            using var candidateJson = JsonDocument.Parse(candidate, new JsonDocumentOptions { MaxDepth = 8 });
            if (!TryString(candidateJson.RootElement, "language", out var language) || language != "it")
                throw new InvalidOperationException("La carta AI deve dichiarare la lingua italiana.");

            var card = CardValidation.Validate(CardValidation.ReadCard(candidate));
            if (card.Game != game)
                throw new InvalidOperationException("Il tipo della carta AI non corrisponde alla richiesta.");
            if (game is "quiz" or "draw" && card.Explanation.Length == 0)
                throw new InvalidOperationException("La carta AI non contiene la spiegazione o i criteri richiesti.");

            var cardData = JsonSerializer.Serialize(new
            {
                card.Game, card.Prompt, card.Answer, card.Explanation, card.Forbidden, card.Variants, topic, difficulty
            });
            var (critique, reviewUsage) = await RequestAsync(CardPrompts.ReviewPrompt(game), cardData, token);
            using var reviewJson = JsonDocument.Parse(critique, new JsonDocumentOptions { MaxDepth = 8 });
            if (reviewJson.RootElement.ValueKind != JsonValueKind.Object ||
                !reviewJson.RootElement.TryGetProperty("valid", out var valid) ||
                valid.ValueKind != JsonValueKind.True)
                throw new InvalidOperationException("La revisione automatica ha respinto la carta AI.");

            card.Id = Guid.NewGuid().ToString();
            return new Generation(card, endpoint.Host, model, MergeUsage(generationUsage, reviewUsage));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("La generazione AI ha superato il tempo disponibile.");
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException("Il provider AI non è raggiungibile o ha rifiutato la richiesta.");
        }
        catch (IOException)
        {
            throw new InvalidOperationException("La risposta del provider AI è incompleta.");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Il provider AI ha restituito una risposta JSON non valida.");
        }
        finally
        {
            capacity.Release();
        }
    }

    private async Task<(string Content, int? Usage)> RequestAsync(string instructions, string input, CancellationToken ct)
    {
        ReserveRequest(ct);
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        if (!string.IsNullOrEmpty(apiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        request.Content = JsonContent.Create(new
        {
            model,
            messages = new[] { new { role = "system", content = instructions }, new { role = "user", content = input } },
            response_format = new { type = "json_object" },
            max_tokens = 850
        });

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if ((int)response.StatusCode == 429)
            throw new InvalidOperationException("Il provider AI ha esaurito la disponibilità per questa richiesta.");
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength > MaximumResponseBytes)
            throw new InvalidOperationException("La risposta del provider AI è troppo grande.");

        using var stream = await response.Content.ReadAsStreamAsync(ct);
        var bytes = new byte[MaximumResponseBytes + 1];
        var length = 0;
        while (length < bytes.Length)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(length), ct);
            if (read == 0)
                break;
            length += read;
        }
        if (length > MaximumResponseBytes)
            throw new InvalidOperationException("La risposta del provider AI è troppo grande.");

        using var json = JsonDocument.Parse(bytes.AsMemory(0, length), new JsonDocumentOptions { MaxDepth = 16 });
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array ||
            choices.GetArrayLength() == 0 || choices[0].ValueKind != JsonValueKind.Object ||
            !choices[0].TryGetProperty("message", out var message) ||
            !TryString(message, "content", out var content))
            throw new InvalidOperationException("Il provider AI non ha restituito una carta leggibile.");

        int? usage = null;
        if (root.TryGetProperty("usage", out var values) && values.ValueKind == JsonValueKind.Object &&
            values.TryGetProperty("total_tokens", out var total) && total.ValueKind == JsonValueKind.Number &&
            total.TryGetInt32(out var count) && count >= 0)
            usage = count;
        return (content, usage);
    }

    private void ReserveRequest(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (quotaLock)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            if (quotaDate != today)
            {
                quotaDate = today;
                usedRequests = 0;
            }
            if (usedRequests >= maximumDailyRequests)
                throw new InvalidOperationException("La quota giornaliera AI di MoscoGame è esaurita.");

            usedRequests++;
        }
    }

    private static int? MergeUsage(int? generation, int? review) =>
        generation.HasValue && review.HasValue && generation.Value <= int.MaxValue - review.Value
            ? generation.Value + review.Value : null;

    private static bool TryString(JsonElement element, string property, out string value)
    {
        value = "";
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(property, out var item) || item.ValueKind != JsonValueKind.String)
            return false;
        value = item.GetString() ?? "";
        return value.Length > 0;
    }

    private static Uri? ReadEndpoint()
    {
        var value = Environment.GetEnvironmentVariable("MOSCO_AI_ENDPOINT")?.Trim();
        return Uri.TryCreate(value, UriKind.Absolute, out var parsed) &&
            parsed.Scheme == Uri.UriSchemeHttps && parsed.Host.Length > 0 &&
            parsed.UserInfo.Length == 0 && parsed.Query.Length == 0 && parsed.Fragment.Length == 0
            ? parsed : null;
    }

    private static int ReadLimit(string name, int fallback, int minimum, int maximum) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out var value)
            ? Math.Clamp(value, minimum, maximum) : fallback;

    internal sealed record Generation(Card Card, string Provider, string Model, int? Tokens);
}
