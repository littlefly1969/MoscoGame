using MoscoGame.Core;

namespace MoscoGame.Cards;

public sealed class CardService
{
    private static readonly CatalogItem[] Starter = BuildStarter();
    private const int MaximumBufferItems = 12;
    private static readonly TimeSpan BufferLifetime = TimeSpan.FromMinutes(15);
    private readonly AiDeckProvider provider;
    private readonly object bufferLock = new();
    private readonly List<PreparedCard> buffer = [];

    public CardService(HttpClient http)
    {
        ArgumentNullException.ThrowIfNull(http);
        provider = new AiDeckProvider(http);
    }

    public IReadOnlyList<Card> Catalog => Starter.Select(item => CardValidation.Copy(item.Card)).ToArray();

    public IReadOnlyList<CardInfo> CatalogMetadata => Starter.Select(item => item.Info).ToArray();

    public Task<Card> NextAsync(string game, bool generate, CancellationToken ct) =>
        NextAsync(new CardQuery(game), generate, ct);

    public async Task<Card> NextAsync(CardQuery query, bool generate, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        query = ValidateQuery(query);
        if (!generate)
            return SelectCatalog(query);

        var candidate = await GenerateItemAsync(query, ct);
        if (WasUsed(query, candidate.Info))
            throw new InvalidOperationException("La carta AI è già stata usata in questa partita.");
        return candidate.Card;
    }

    public async Task<Card> GenerateAsync(string game, string topic, CancellationToken ct) =>
        (await GenerateItemAsync(ValidateQuery(new CardQuery(game, topic)), ct)).Card;

    public async Task<CatalogItem> GeneratePreviewAsync(CardQuery query, CancellationToken ct) =>
        await GenerateItemAsync(ValidateQuery(query), ct);

    /// <summary>Prepara una carta sperimentale per una successiva selezione ibrida.</summary>
    public async Task PrepareAsync(string roomId, CardQuery query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(roomId))
            throw new ArgumentException("Indica la partita che userà la carta.", nameof(roomId));
        query = ValidateQuery(query);
        var candidate = await GenerateItemAsync(query, ct);
        ct.ThrowIfCancellationRequested();
        if (WasUsed(query, candidate.Info))
            throw new InvalidOperationException("La carta AI è già stata usata in questa partita.");

        lock (bufferLock)
        {
            var now = DateTimeOffset.UtcNow;
            buffer.RemoveAll(item => item.ValidUntil <= now);
            if (buffer.Any(item => item.RoomId == roomId && item.Item.Info.Fingerprint == candidate.Info.Fingerprint))
                return;
            if (buffer.Count == MaximumBufferItems)
                buffer.RemoveAt(0);
            buffer.Add(new PreparedCard(roomId, candidate, now + BufferLifetime));
        }
    }

    /// <summary>Usa il buffer sperimentale della partita oppure il catalogo approvato.</summary>
    public Card NextHybrid(string roomId, CardQuery query)
    {
        query = ValidateQuery(query);
        lock (bufferLock)
        {
            var now = DateTimeOffset.UtcNow;
            buffer.RemoveAll(item => item.ValidUntil <= now);
            var position = buffer.FindIndex(item => item.RoomId == roomId && Matches(query, item.Item.Info));
            if (position >= 0)
            {
                var card = buffer[position].Item.Card;
                buffer.RemoveAt(position);
                return CardValidation.Copy(card);
            }
        }

        return SelectCatalog(query);
    }

    public static Card ParseImport(string json)
    {
        var card = CardValidation.Validate(CardValidation.ReadCard(json));
        card.Id = Guid.NewGuid().ToString();
        return card;
    }

    public static string Fingerprint(Card card) => CardValidation.Fingerprint(card);

    internal static Card? FindStarter(string id) =>
        Starter.FirstOrDefault(item => item.Card.Id == id) is { } found ? CardValidation.Copy(found.Card) : null;

    private async Task<CatalogItem> GenerateItemAsync(CardQuery query, CancellationToken ct)
    {
        var generated = await provider.GenerateAsync(query.Game, query.Theme, query.Difficulty, ct);
        var info = new CardInfo(generated.Card.Id, query.Game, query.Theme, query.Difficulty ?? 2,
            "it", "famiglia", "ai", "", "verificata automaticamente", 1,
            CardValidation.Fingerprint(generated.Card), generated.Provider, generated.Model,
            AiDeckProvider.PromptVersion, generated.Tokens);
        return new CatalogItem(generated.Card, info);
    }

    private static CardQuery ValidateQuery(CardQuery query)
    {
        var theme = CardValidation.Clean(query.Theme, 100, "tema");
        if (query.Difficulty is < 1 or > 3)
            throw new InvalidOperationException("La difficoltà deve essere compresa fra 1 e 3.");
        return query with { Game = CardValidation.Game(query.Game), Theme = theme };
    }

    private static Card SelectCatalog(CardQuery query)
    {
        var choices = Starter.Where(item => Matches(query, item.Info)).ToArray();
        if (choices.Length == 0)
            throw new InvalidOperationException("Nessuna carta nuova soddisfa i filtri. Cambia tema, importa una carta o scegli un'altra prova.");
        return CardValidation.Copy(choices[Random.Shared.Next(choices.Length)].Card);
    }

    private static bool Matches(CardQuery query, CardInfo info) =>
        info.Game == query.Game && (query.Difficulty is null || query.Difficulty == info.Difficulty) &&
        (query.Theme.Length == 0 || CardValidation.Normalize(query.Theme) == CardValidation.Normalize(info.Theme)) &&
        !WasUsed(query, info);

    private static bool WasUsed(CardQuery query, CardInfo info) =>
        query.UsedIds?.Contains(info.Id) == true || query.UsedFingerprints?.Contains(info.Fingerprint) == true;

    private static CatalogItem[] BuildStarter()
    {
        var entries = new List<CatalogItem>();
        foreach (var (theme, difficulty, rows) in StarterDeck.Taboo)
        {
            foreach (var row in ReadRows(rows))
            {
                var card = new Card { Game = "words", Prompt = row[0], Answer = row[0], Forbidden = row[1..].ToList() };
                entries.Add(StarterItem(card, theme, difficulty));
            }
        }

        foreach (var (theme, difficulty, rows) in StarterDeck.Drawings)
        {
            foreach (var row in ReadRows(rows))
            {
                var card = new Card
                {
                    Game = "draw", Prompt = row[0], Answer = row[0], Variants = SplitVariants(row[1]),
                    Explanation = row[2]
                };
                entries.Add(StarterItem(card, theme, difficulty));
            }
        }

        foreach (var (theme, difficulty, answer) in StarterPuzzles.LipCards)
            entries.Add(StarterItem(new Card { Game = "lips", Answer = answer }, theme, difficulty));

        foreach (var (theme, difficulty, prompt, answer) in StarterPuzzles.DiscoverCards)
            entries.Add(StarterItem(new Card { Game = "discover", Prompt = prompt, Answer = answer }, theme, difficulty));

        foreach (var (theme, difficulty, rows) in StarterDeck.Questions)
        {
            foreach (var row in ReadRows(rows))
            {
                var card = new Card
                {
                    Game = "quiz", Prompt = row[0], Answer = row[1], Variants = SplitVariants(row[2]),
                    Explanation = row[3]
                };
                entries.Add(StarterItem(card, theme, difficulty));
            }
        }

        foreach (var (answer, variants, frames) in MorphDeck.Scenes())
        {
            var card = new Card
            {
                Game = "morph", Prompt = "Che cosa sta apparendo?", Answer = answer,
                Variants = variants.ToList(), Frames = frames
            };
            entries.Add(StarterItem(card, "Forme e animali", 1));
        }

        foreach (var (card, theme, difficulty) in PartyCatalog.TextCards())
            entries.Add(StarterItem(card, theme, difficulty));
        foreach (var (card, theme, difficulty) in ZoomDeck.Scenes())
            entries.Add(StarterItem(card, theme, difficulty));

        if (entries.Select(entry => entry.Info.Fingerprint).Distinct().Count() != entries.Count)
            throw new InvalidOperationException("Il catalogo iniziale contiene carte duplicate.");
        return entries.ToArray();
    }

    private static CatalogItem StarterItem(Card input, string theme, int difficulty)
    {
        Card card;
        try
        {
            card = CardValidation.Validate(input, trustedSvg: true);
        }
        catch (InvalidOperationException failure)
        {
            throw new InvalidOperationException($"Carta iniziale «{(input.Prompt.Length == 0 ? input.Answer : input.Prompt)}»: {failure.Message}", failure);
        }
        var fingerprint = CardValidation.Fingerprint(card);
        card.Id = new Guid(Convert.FromHexString(fingerprint[..32])).ToString();
        return new CatalogItem(card, new CardInfo(card.Id, card.Game, theme, difficulty,
            "it", "famiglia", "catalogo MoscoGame", "Contenuto originale incluso in MoscoGame",
            "approvata", 1, fingerprint));
    }

    private static IEnumerable<string[]> ReadRows(string rows) =>
        rows.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(row => row.Split('|', StringSplitOptions.TrimEntries));

    private static List<string> SplitVariants(string value) =>
        value == "-" ? [] : value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    private sealed record PreparedCard(string RoomId, CatalogItem Item, DateTimeOffset ValidUntil);
}

public sealed record CardQuery(string Game, string Theme = "", int? Difficulty = null,
    IReadOnlySet<string>? UsedIds = null, IReadOnlySet<string>? UsedFingerprints = null);

public sealed record CardInfo(string Id, string Game, string Theme, int Difficulty, string Language, string Audience,
    string Origin, string License, string ReviewState, int Revision, string Fingerprint,
    string? Provider = null, string? Model = null, string? PromptVersion = null, int? Tokens = null,
    string? Reviewer = null);

public sealed record CatalogItem(Card Card, CardInfo Info);
