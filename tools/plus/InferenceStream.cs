using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace MoscoGame.Plus;

internal sealed partial class OpenAiPlan
{
    // A gateway can remove or replace Content-Type. Require actual SSE framing
    // and a completed Responses event, regardless of the advertised media type.
    private static async Task<string> ReadInferenceAsync(HttpResponseMessage response, CancellationToken ct)
    {
        int status = (int)response.StatusCode;
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct), Encoding.UTF8);
        var content = new StringBuilder();
        var eventData = new StringBuilder();
        StringBuilder? json = null;
        var started = false;
        await foreach (var line in ReadLinesAsync(reader, ct))
        {
            if (json != null)
            {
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
                eventData.Append(line.AsSpan(line.Length > 5 && line[5] == ' ' ? 6 : 5));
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
                    content.Append(String(root, "delta"));
                    if (content.Length > 16 * 1024) throw new ReplyTooLarge();
                    break;
                case "response.completed":
                    if (root.TryGetProperty("response", out var result) &&
                        (result.ValueKind != JsonValueKind.Object || String(result, "status") is not (null or "completed") || HasError(result)))
                        throw new PlanFailure("incomplete", "Risposta non completata.", ErrorCode(result), status);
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

    // Bound even a single unterminated line. A completed event should return
    // immediately without waiting for the server to close the connection.
    private static async IAsyncEnumerable<string> ReadLinesAsync(StreamReader reader,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var buffer = new char[4096];
        var line = new StringBuilder();
        var remaining = JsonLimit;
        var afterCr = false;
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), ct)) != 0)
        {
            for (var i = 0; i < count; i++)
            {
                if (--remaining < 0) throw new ReplyTooLarge();
                var ch = buffer[i];
                bool skip = afterCr && ch == '\n';
                afterCr = ch == '\r';
                if (skip) continue;
                if (ch is '\n' or '\r')
                {
                    yield return line.ToString();
                    line.Clear();
                }
                else line.Append(ch);
            }
        }
        if (line.Length > 0) yield return line.ToString();
    }
}
