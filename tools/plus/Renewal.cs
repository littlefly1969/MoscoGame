using System.Text.Json;

namespace MoscoGame.Plus;

internal sealed partial class OpenAiPlan
{
    private static DateTimeOffset Expiration(JsonElement body)
    {
        if (!body.TryGetProperty("expires_in", out var value) || !value.TryGetInt32(out var seconds))
            seconds = 3600;
        return DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(seconds, 1, 3600));
    }

    // Only the connector loop renews its own in-memory session, between jobs.
    internal async Task<Session> RenewIfDueAsync(Session current, CancellationToken ct)
    {
        if (current.Expires > DateTimeOffset.UtcNow.AddSeconds(90)) return current;
        if (current.Refresh.Length == 0)
            throw new InvalidOperationException("Sessione terminata. Accedi di nuovo a ChatGPT.");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token", ["client_id"] = current.Client,
            ["refresh_token"] = current.Refresh, ["resource"] = Resource
        });
        using var response = await http.PostAsync(Issuer + "/api/accounts/oauth/token", form, ct);
        await RequireSuccessAsync(response, "Rinnovo del piano ChatGPT", ct);
        using var json = await ReadContentAsync(response, ct);
        var body = json.RootElement;
        var scope = String(body, "scope")?.Split(' ') ?? [];
        var updated = new Session(current.Client, String(body, "access_token") ?? "",
            String(body, "refresh_token") ?? "", current.Revocation, Expiration(body));
        if (updated.Access.Length == 0 || updated.Refresh.Length == 0 ||
            !scope.Contains("chatgpt.tokens.use.direct") || !scope.Contains("resource.invoke") ||
            !string.Equals(String(body, "token_type"), "Bearer", StringComparison.OrdinalIgnoreCase))
        {
            await RevokeAsync(updated);
            throw new InvalidOperationException("Autorizzazione ChatGPT non rinnovata. Accedi di nuovo.");
        }
        return updated;
    }
}
