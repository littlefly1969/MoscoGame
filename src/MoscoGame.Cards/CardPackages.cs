using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MoscoGame.Core;

namespace MoscoGame.Cards;

public static class CardPackages
{
    private const int Version = 1;
    private const int MaximumPackageBytes = 4 * 1024 * 1024;
    private const int MaximumRows = 200;

    public static string Export(string name, IEnumerable<PackageCard> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        name = Required(name, 100, "nome del pacchetto");
        var entries = cards.Take(MaximumRows + 1).Select(ValidateEntry).ToArray();
        if (entries.Length is 0 or > MaximumRows)
            throw new InvalidOperationException("Un pacchetto contiene da 1 a 200 carte.");
        if (entries.Select(entry => CardValidation.Fingerprint(entry.Card)).Distinct().Count() != entries.Length)
            throw new InvalidOperationException("Il pacchetto contiene carte duplicate.");

        var payload = JsonSerializer.SerializeToElement(entries, CardValidation.JsonOptions);
        var json = JsonSerializer.Serialize(new
        {
            manifest = new { version = Version, name, sha256 = Checksum(payload), count = entries.Length },
            cards = payload
        }, CardValidation.JsonOptions);
        if (Encoding.UTF8.GetByteCount(json) > MaximumPackageBytes)
            throw new InvalidOperationException("Il pacchetto supera 4 MiB.");
        return json;
    }

    public static PackagePreview Preview(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidOperationException("Inserisci un pacchetto JSON.");
        if (Encoding.UTF8.GetByteCount(json) > MaximumPackageBytes)
            throw new InvalidOperationException("Il pacchetto supera 4 MiB.");

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("manifest", out var manifest) || manifest.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("cards", out var cards) || cards.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("Manifest o elenco delle carte mancante.");

            var version = ReadInteger(manifest, "version");
            if (version != Version)
                throw new InvalidOperationException("Versione del pacchetto non supportata.");
            var name = Required(ReadString(manifest, "name"), 100, "nome del pacchetto");
            var checksum = ReadString(manifest, "sha256");
            var count = cards.GetArrayLength();
            if (count is 0 or > MaximumRows || ReadInteger(manifest, "count") != count)
                throw new InvalidOperationException("Il numero di carte del pacchetto non è valido.");
            if (!string.Equals(checksum, Checksum(cards), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Il checksum del pacchetto non corrisponde al contenuto.");

            var rows = new List<PackageRow>(count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var element in cards.EnumerateArray())
            {
                var index = rows.Count + 1;
                try
                {
                    if (Encoding.UTF8.GetByteCount(element.GetRawText()) > CardValidation.MaximumCardBytes)
                        throw new InvalidOperationException("La carta JSON supera 1 MiB.");
                    var supplied = element.Deserialize<PackageCard>(CardValidation.JsonOptions) ??
                        throw new InvalidOperationException("La carta è vuota.");
                    var entry = ValidateEntry(supplied);
                    if (!seen.Add(CardValidation.Fingerprint(entry.Card)))
                        throw new InvalidOperationException("Carta duplicata nel pacchetto.");
                    rows.Add(new PackageRow(index, entry, null));
                }
                catch (InvalidOperationException failure)
                {
                    rows.Add(new PackageRow(index, null, failure.Message));
                }
                catch (JsonException)
                {
                    rows.Add(new PackageRow(index, null, "Formato della carta non valido."));
                }
            }

            return new PackagePreview(name, rows.AsReadOnly());
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Il pacchetto JSON ha un formato non valido.");
        }
    }

    public static IReadOnlyList<CatalogItem> Approve(PackagePreview preview, IEnumerable<int> selected, string reviewer)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(selected);
        reviewer = Required(reviewer, 80, "revisore");
        var rows = preview.Rows.ToDictionary(row => row.Index);
        var approved = new List<CatalogItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var index in selected.Distinct())
        {
            if (!rows.TryGetValue(index, out var row) || row.Entry is null)
                throw new InvalidOperationException($"La carta {index} non può essere approvata.");
            var entry = ValidateEntry(row.Entry);
            var card = entry.Card;
            var fingerprint = CardValidation.Fingerprint(card);
            if (!seen.Add(fingerprint))
                throw new InvalidOperationException($"La carta {index} è un duplicato.");
            card.Id = Guid.NewGuid().ToString();
            var info = new CardInfo(card.Id, card.Game, entry.Theme, entry.Difficulty, entry.Language, entry.Audience,
                entry.Origin, entry.License, "approvata", 1, fingerprint, Reviewer: reviewer);
            approved.Add(new CatalogItem(card, info));
        }
        return approved;
    }

    private static PackageCard ValidateEntry(PackageCard entry)
    {
        if (entry?.Card is null)
            throw new InvalidOperationException("La carta del pacchetto è vuota.");
        if (entry.Difficulty is < 1 or > 3 || entry.Language != "it")
            throw new InvalidOperationException("Il pacchetto richiede lingua italiana e difficoltà da 1 a 3.");

        return new PackageCard(CardValidation.Validate(entry.Card),
            Required(entry.Theme, 100, "tema"), entry.Difficulty, entry.Language,
            Required(entry.Audience, 40, "pubblico"),
            Required(entry.Origin, 200, "provenienza"), Required(entry.License, 200, "licenza"));
    }

    private static string Checksum(JsonElement cards) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(cards, CardValidation.JsonOptions)));

    private static string Required(string? text, int length, string field)
    {
        var value = CardValidation.Clean(text, length, field);
        if (value.Length == 0)
            throw new InvalidOperationException($"Compila il campo {field}.");
        return value;
    }

    private static string? ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static int? ReadInteger(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var number) ? number : null;
}

public sealed record PackageCard(Card Card, string Theme, int Difficulty, string Language, string Audience,
    string Origin, string License);

public sealed record PackageRow(int Index, PackageCard? Entry, string? Error);

public sealed class PackagePreview
{
    internal PackagePreview(string name, IReadOnlyList<PackageRow> rows)
    {
        Name = name;
        Rows = rows;
    }

    public string Name { get; }
    public IReadOnlyList<PackageRow> Rows { get; }
}

public sealed record CardInfo(string Id, string Game, string Theme, int Difficulty, string Language, string Audience,
    string Origin, string License, string ReviewState, int Revision, string Fingerprint, string Reviewer);

public sealed record CatalogItem(Card Card, CardInfo Info);
