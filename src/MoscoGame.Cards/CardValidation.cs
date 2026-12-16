using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MoscoGame.Core;

namespace MoscoGame.Cards;

internal static class CardValidation
{
    internal const int MaximumCardBytes = 1024 * 1024;
    private const int MaximumFrameBytes = 48 * 1024;
    private const int MaximumImageDimension = 1024;
    private const string PngPrefix = "data:image/png;base64,";
    private const string TrustedSvgPrefix = "data:image/svg+xml;base64,";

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

    internal static Card Validate(Card input, bool trustedSvg = false)
    {
        var game = Game(input.Game);
        var prompt = Clean(input.Prompt, 500, "testo");
        var answer = Clean(input.Answer, 160, "risposta");
        var explanation = Clean(input.Explanation, 1000, "spiegazione");
        var forbidden = CleanList(input.Forbidden, 5, 64, "parole vietate");
        var variants = CleanList(input.Variants, 12, 160, "varianti");
        var frames = input.Frames?.ToList() ?? [];
        var items = CleanList(input.Items, 5, game == "person" ? 240 : 100, "elementi");
        var credit = input.PhotoCredit;
        if (credit != null)
        {
            if (game != "zoom") throw new InvalidOperationException("La provenienza fotografica appartiene solo allo Zoom.");
            credit = PartyGameRules.ValidateCredit(credit);
        }

        if (game is "words" or "draw" or "mime")
        {
            if (answer.Length == 0)
                answer = Clean(prompt, 160, "soggetto");
            if (prompt.Length == 0)
                prompt = answer;
            if (Normalize(prompt) != Normalize(answer))
                throw new InvalidOperationException("Per questa prova testo e risposta devono indicare lo stesso soggetto.");
        }

        if (game == "guillotine") prompt = PartyGameRules.GuillotinePrompt;
        if (game == "person") prompt = PartyGameRules.PersonPrompt;
        if (game == "zoom") prompt = PartyGameRules.ZoomPrompt;
        if (game == "order" && answer.Length == 0) answer = PartyGameRules.OrderAnswer(items);
        if (game == "morph" && prompt.Length == 0)
            prompt = "Che cosa sta apparendo?";

        RequireText(answer, "Inserisci una risposta.");
        if (game == "lips")
        {
            answer = answer.Normalize();
            if (!PuzzleFormat.IsValidLips(answer) || prompt.Length != 0)
                throw new InvalidOperationException("Per Lettura delle labbra inserisci solo la frase in answer (1–6 parole, massimo 48 caratteri) e lascia prompt vuoto.");
        }
        else
            RequireText(prompt, "Inserisci il testo della carta.");

        if (game == "discover")
        {
            answer = answer.Normalize();
            if (variants.Count != 0)
                throw new InvalidOperationException("Scova la parola richiede una soluzione esatta, senza varianti.");
            if (!PuzzleFormat.IsValidDiscover(prompt, answer))
                throw new InvalidOperationException("Per Scova la parola usa un indizio di massimo 60 caratteri e una frase di 3–9 parole, fino a 12 caratteri ciascuna e 55 in tutto, senza anticiparla nell’indizio.");
        }

        if (game is "quiz" or "morph")
        {
            var publicText = Normalize(prompt);
            var endOfQuestion = prompt.LastIndexOf('?');
            var trailingText = endOfQuestion >= 0 ? Normalize(prompt[(endOfQuestion + 1)..]) : "";
            foreach (var solution in variants.Prepend(answer))
            {
                var normalized = Normalize(solution);
                // A quiz may mention its answer in context, for example as one candidate in a logic puzzle.
                if (normalized == publicText || ContainsPhrase(trailingText, normalized) ||
                    game == "morph" && normalized.Length > 2 && ContainsPhrase(publicText, normalized) ||
                    ContainsPhrase(publicText, $"risposta {normalized}") ||
                    ContainsPhrase(publicText, $"soluzione {normalized}") ||
                    ContainsPhrase(publicText, $"risposta e {normalized}") ||
                    ContainsPhrase(publicText, $"soluzione e {normalized}"))
                    throw new InvalidOperationException("Il testo pubblico della carta contiene la soluzione.");
            }
        }

        if (game == "words")
        {
            if (forbidden.Count != 5)
                throw new InvalidOperationException("Servono cinque parole vietate distinte.");
            var target = Normalize(answer);
            if (forbidden.Select(Normalize).Any(word =>
                    ContainsPhrase(word, target) || ContainsPhrase(target, word) || SameInflection(word, target)))
                throw new InvalidOperationException("Il soggetto non può comparire fra le parole vietate.");
        }
        else if (forbidden.Count != 0)
        {
            throw new InvalidOperationException("Le parole vietate appartengono solo alla prova Parole vietate.");
        }

        if (game is "morph" or "zoom")
        {
            if (frames.Count is < 4 or > 12)
                throw new InvalidOperationException("Una trasformazione deve contenere da 4 a 12 fotogrammi.");
            foreach (var frame in frames)
            {
                if (game == "morph" && trustedSvg && frame?.StartsWith(TrustedSvgPrefix, StringComparison.Ordinal) == true)
                    continue;
                ValidatePngFrame(frame, game == "zoom");
            }
            if (frames.Distinct(StringComparer.Ordinal).Count() < 3)
                throw new InvalidOperationException("Una trasformazione deve contenere almeno tre fotogrammi diversi.");
        }
        else if (frames.Count != 0)
        {
            throw new InvalidOperationException("I fotogrammi appartengono solo alla prova Trasformazione.");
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
            Frames = frames, Items = items, PhotoCredit = credit
        };
        PartyGameRules.Validate(result);
        return result;
    }

    internal static string Game(string? game) => game?.Trim().ToLowerInvariant() switch
    {
        "quiz" => "quiz",
        "words" => "words",
        "draw" => "draw",
        "morph" => "morph",
        "lips" => "lips",
        "discover" => "discover",
        "guillotine" => "guillotine",
        "zoom" => "zoom",
        "mime" => "mime",
        "person" => "person",
        "order" => "order",
        _ => throw new InvalidOperationException("Tipo di prova sconosciuto.")
    };

    internal static Card Copy(Card card) => new()
    {
        Id = card.Id,
        Game = card.Game,
        Prompt = card.Prompt,
        Answer = card.Answer,
        Explanation = card.Explanation,
        Forbidden = [.. card.Forbidden],
        Variants = [.. card.Variants],
        Frames = [.. card.Frames],
        Items = [.. card.Items], PhotoCredit = card.PhotoCredit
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

    private static void RequireText(string text, string message)
    {
        if (Normalize(text).Length == 0)
            throw new InvalidOperationException(message);
    }

    private static List<string> CleanList(IEnumerable<string>? items, int maximum, int length, string field)
    {
        var values = (items ?? []).Select(value => Clean(value, length, field)).ToList();
        if (values.Count > maximum)
            throw new InvalidOperationException($"Il campo {field} accetta al massimo {maximum} elementi.");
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

    private static void ValidatePngFrame(string? frame, bool strictChunks)
    {
        if (frame?.StartsWith(PngPrefix, StringComparison.Ordinal) != true ||
            frame.Length > PngPrefix.Length + (MaximumFrameBytes + 2) / 3 * 4)
            throw new InvalidOperationException("Ogni fotogramma deve essere un PNG base64 di al massimo 48 KiB.");

        var data = new byte[MaximumFrameBytes];
        if (!Convert.TryFromBase64Chars(frame.AsSpan(PngPrefix.Length), data, out var length) ||
            !IsPng(data.AsSpan(0, length), strictChunks))
            throw new InvalidOperationException("Fotogramma PNG non valido. Usa immagini statiche fino a 1024 × 1024 pixel.");
    }

    private static bool IsPng(ReadOnlySpan<byte> data, bool strictChunks)
    {
        if (data.Length < 45 || !data[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            BinaryPrimitives.ReadUInt32BigEndian(data[8..]) != 13 || !data[12..16].SequenceEqual("IHDR"u8))
            return false;

        var width = BinaryPrimitives.ReadInt32BigEndian(data[16..]);
        var height = BinaryPrimitives.ReadInt32BigEndian(data[20..]);
        var depth = data[24];
        var color = data[25];
        var channels = color switch { 0 or 3 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 0 };
        var validDepth = depth is 8 or 16 || depth is 1 or 2 or 4 && color is 0 or 3;
        if (width is < 1 or > MaximumImageDimension || height is < 1 or > MaximumImageDimension ||
            channels == 0 || !validDepth || color == 3 && depth == 16 ||
            data[26] != 0 || data[27] != 0 || data[28] > 1)
            return false;

        var interlaced = data[28] != 0;
        var position = 8;
        var imageDataEnded = false;
        var hasPalette = false;
        using var idat = new MemoryStream();
        while (position <= data.Length - 12)
        {
            var chunkLength = BinaryPrimitives.ReadInt32BigEndian(data[position..]);
            if (chunkLength < 0 || chunkLength > data.Length - position - 12)
                return false;
            var typeAndData = data.Slice(position + 4, chunkLength + 4);
            var expectedCrc = BinaryPrimitives.ReadUInt32BigEndian(data[(position + 8 + chunkLength)..]);
            if (PngCrc(typeAndData) != expectedCrc)
                return false;

            var type = typeAndData[..4];
            var content = typeAndData[4..];
            // New Zoom media must not carry hidden text, EXIF, profiles or unknown chunks.
            // Accept only the standard raster chunks and bounded color/transparency settings.
            if (strictChunks && !type.SequenceEqual("IHDR"u8) && !type.SequenceEqual("PLTE"u8)
                && !type.SequenceEqual("IDAT"u8) && !type.SequenceEqual("IEND"u8)
                && !(type.SequenceEqual("tRNS"u8) && chunkLength is > 0 and <= 256)
                && !(type.SequenceEqual("sRGB"u8) && chunkLength == 1)
                && !(type.SequenceEqual("gAMA"u8) && chunkLength == 4)
                && !(type.SequenceEqual("cHRM"u8) && chunkLength == 32)
                && !(type.SequenceEqual("pHYs"u8) && chunkLength == 9))
                return false;
            if (type.SequenceEqual("IDAT"u8))
            {
                if (imageDataEnded || color == 3 && !hasPalette)
                    return false;
                idat.Write(content);
            }
            else
            {
                imageDataEnded |= idat.Length != 0;
                if (type.SequenceEqual("IEND"u8))
                    return chunkLength == 0 && position + 12 == data.Length && idat.Length != 0 &&
                        ValidScanlines(idat, width, height, depth * channels, interlaced);
                if (type.SequenceEqual("IHDR"u8) && position != 8)
                    return false;
                if (type.SequenceEqual("PLTE"u8))
                {
                    if (imageDataEnded || hasPalette || chunkLength is < 3 or > 768 || chunkLength % 3 != 0)
                        return false;
                    hasPalette = true;
                }
                if (type.SequenceEqual("acTL"u8) || type.SequenceEqual("fcTL"u8) || type.SequenceEqual("fdAT"u8))
                    return false;
            }
            position += chunkLength + 12;
        }

        return false;
    }

    private static bool ValidScanlines(Stream idat, int width, int height, int bitsPerPixel, bool interlaced)
    {
        idat.Position = 0;
        try
        {
            using var zlib = new ZLibStream(idat, CompressionMode.Decompress, true);
            var line = new byte[(width * bitsPerPixel + 7) / 8 + 1];
            if (!interlaced)
                return ReadRows(zlib, line, line.Length, height) && zlib.ReadByte() == -1;

            // Adam7 describes the image as seven rectangular passes at different strides.
            (int StartX, int StartY, int StepX, int StepY)[] passes =
                [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];
            foreach (var (startX, startY, stepX, stepY) in passes)
            {
                if (startX >= width || startY >= height)
                    continue;
                var columns = (width - startX + stepX - 1) / stepX;
                var rows = (height - startY + stepY - 1) / stepY;
                if (!ReadRows(zlib, line, (columns * bitsPerPixel + 7) / 8 + 1, rows))
                    return false;
            }

            return zlib.ReadByte() == -1;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static bool ReadRows(Stream stream, byte[] line, int count, int rows)
    {
        for (var row = 0; row < rows; row++)
        {
            stream.ReadExactly(line.AsSpan(0, count));
            if (line[0] > 4)
                return false;
        }
        return true;
    }

    private static uint PngCrc(ReadOnlySpan<byte> data)
    {
        uint crc = 0xffffffff;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xedb88320u : 0);
        }
        return ~crc;
    }
}
