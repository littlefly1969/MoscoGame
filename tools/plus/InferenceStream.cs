using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using MoscoGame.Cards;

namespace MoscoGame.Plus;

internal sealed partial class OpenAiPlan
{
    // A gateway can remove or replace Content-Type. Require actual SSE framing
    // and a completed Responses event, regardless of the advertised media type.
    private static async Task<string> ReadInferenceAsync(HttpResponseMessage response, int textLimit, CancellationToken ct,PlanTrace? trace)
    {
        int status = (int)response.StatusCode;
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct), Encoding.UTF8);
        var content = new StringBuilder();
        var eventData = new StringBuilder();
        StringBuilder? json = null;
        var started = false;
        // Metadata repeats for every delta and final events can repeat the entire output.
        // Consume incrementally, bounding individual events separately from total traffic.
        var streamLimit = textLimit == PlanCards.MaxCardChars ? 4 * 1024 * 1024 : 16 * 1024 * 1024;
        await foreach (var line in ReadLinesAsync(reader, streamLimit, ct))
        {
            if (json != null)
            {
                if (json.Length + 1 + line.Length > JsonLimit) throw new ReplyTooLarge();
                json.Append('\n').Append(line);
                continue;
            }
            if (!started)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var first = line.TrimStart();
                if (first.StartsWith('{') || first.StartsWith('['))
                {
                    json = new StringBuilder(line);
                    continue;
                }
                if (first.StartsWith('<'))
                    throw new PlanFailure("stream_html", "Ricevuta una pagina al posto degli eventi.", httpStatus: status);
                if (!line.StartsWith(':') && !line.StartsWith("event:", StringComparison.Ordinal) &&
                    !line.StartsWith("data:", StringComparison.Ordinal) && !line.StartsWith("id:", StringComparison.Ordinal) &&
                    !line.StartsWith("retry:", StringComparison.Ordinal))
                    throw new PlanFailure("stream", "Formato di risposta non riconosciuto.", httpStatus: status);
                started = true;
            }
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (eventData.Length > 0) eventData.Append('\n');
                var offset = line.Length > 5 && line[5] == ' ' ? 6 : 5;
                if (eventData.Length + line.Length - offset > JsonLimit) throw EventTooLarge();
                eventData.Append(line.AsSpan(offset));
                continue;
            }
            if (line.Length != 0 || eventData.Length == 0) continue;

            var data = eventData.ToString();
            eventData.Clear();
            if (data == "[DONE]") break;
            using var item = ParseEvent(data, status);
            var root = item.RootElement;
            if (HasError(root))
                throw new PlanFailure("incomplete", "Errore nel flusso ChatGPT.", ErrorCode(root), status);
            switch (String(root, "type"))
            {
                case "response.output_text.delta":
                    var delta = String(root, "delta");
                    if (delta != null && delta.Length > textLimit - content.Length)
                        throw new PlanFailure("text_size", "Testo generato troppo lungo.");
                    content.Append(delta);
                    break;
                case "response.completed":
                    if (root.TryGetProperty("response", out var result) &&
                        (result.ValueKind != JsonValueKind.Object || String(result, "status") is not (null or "completed") || HasError(result)))
                        throw new PlanFailure("incomplete", "Risposta non completata.", ErrorCode(result), status);
                    if(trace!=null && result.ValueKind==JsonValueKind.Object)
                    {
                        var name=String(result,"model");
                        if(PlanReport.ModelName(name)) trace.ResponseModel=name;
                        if(result.TryGetProperty("reasoning",out var reasoning) &&
                            String(reasoning,"effort") is {} effort && PlanReport.KnownEffort(effort))
                            trace.Effort=effort;
                    }
                    if (content.Length > 0) return content.ToString();
                    throw new PlanFailure("empty", "Nessuna carta nel flusso completato.", httpStatus: status);
                case "response.failed":
                case "response.incomplete":
                case "error":
                    throw new PlanFailure("incomplete", "ChatGPT non ha completato la risposta.", ErrorCode(root), status);
            }
        }
        if (json != null)
        {
            using var body = ParseEvent(json.ToString(), status);
            var root = body.RootElement;
            if (HasError(root) || String(root, "type") is "error" or "response.failed" or "response.incomplete")
                throw new PlanFailure("stream_error", "Errore del servizio senza eventi.", ErrorCode(root), status);
            throw new PlanFailure("stream_json", "Risposta JSON senza eventi.", httpStatus: status);
        }
        if (!started) throw new PlanFailure("stream_empty", "Risposta vuota.", httpStatus: status);
        throw new PlanFailure("incomplete", "Flusso interrotto prima della conferma di completamento.", httpStatus: status);
    }

    private static bool HasError(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty("error", out var error) &&
        error.ValueKind != JsonValueKind.Null;

    private static string? ErrorCode(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return null;
        if (value.TryGetProperty("response", out var nested) && nested.ValueKind == JsonValueKind.Object)
            value = nested;
        if (value.TryGetProperty("error", out var error))
        {
            if (error.ValueKind == JsonValueKind.String) return error.GetString();
            if (String(error, "code") is {} code) return code;
        }
        return String(value, "code") ??
            (value.TryGetProperty("incomplete_details", out var why) ? String(why, "reason") : null);
    }

    private static JsonDocument ParseEvent(string data, int status)
    {
        try { return JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 24, AllowDuplicateProperties = false }); }
        catch (JsonException) { throw new PlanFailure("json", "JSON non leggibile.", httpStatus: status); }
    }

    private static PlanFailure EventTooLarge() => new("event_size", "Singolo evento ChatGPT troppo grande.");

    // Bound even a single unterminated line. A completed event should return
    // immediately without waiting for the server to close the connection.
    private static async IAsyncEnumerable<string> ReadLinesAsync(StreamReader reader, int remaining,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var buffer = new char[4096];
        var line = new StringBuilder();
        var afterCr = false;
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), ct)) != 0)
        {
            for (var i = 0; i < count; i++)
            {
                if (--remaining < 0) throw new PlanFailure("stream_size", "Flusso di eventi troppo grande.");
                var ch = buffer[i];
                bool skip = afterCr && ch == '\n';
                afterCr = ch == '\r';
                if (skip) continue;
                if (ch is '\n' or '\r')
                {
                    yield return line.ToString();
                    line.Clear();
                }
                else
                {
                    if (line.Length >= JsonLimit) throw EventTooLarge();
                    line.Append(ch);
                }
            }
        }
        if (line.Length > 0) yield return line.ToString();
    }
}
