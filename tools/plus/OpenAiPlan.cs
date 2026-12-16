using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace MoscoGame.Plus;

internal sealed partial class OpenAiPlan(HttpClient http)
{
    private const string Issuer = "https://auth.openai.com";
    private const string Resource = "https://api.openai.com/v1";
    private const string DynamicClient = "dynamic_agent_client";
    private const string Scopes = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
    private const int JsonLimit = 256 * 1024;

    internal async Task<Session> SignInAsync(ProfileStore profile, bool consent, CancellationToken ct,
        Func<Uri, Task>? openBrowser = null)
    {
        using var configuration = await ReadJsonAsync(Issuer + "/.well-known/openid-configuration", ct);
        if (String(configuration.RootElement, "issuer") != Issuer)
            throw new InvalidOperationException("Identità del servizio OAuth non verificata.");
        var keys = IssuerEndpoint(configuration.RootElement, "jwks_uri");
        var revocation = IssuerEndpoint(configuration.RootElement, "revocation_endpoint");
        var previous = profile.Read();
        if (previous is not null && (!SafeIdentifier(previous.ClientId) || previous.ClientId == DynamicClient ||
            string.IsNullOrWhiteSpace(previous.Subject)))
            throw new InvalidOperationException("Il profilo locale contiene una registrazione OAuth non valida.");

        var (tokenResponse, clientId, nonce) = await ExchangeCodeAsync(profile.HostId, previous?.ClientId, consent,
            openBrowser ?? OpenBrowserAsync, ct);
        using var token = tokenResponse;
        var session = new Session(clientId, String(token.RootElement, "access_token") ?? "",
            String(token.RootElement, "refresh_token") ?? "", revocation, Expiration(token.RootElement));

        try
        {
            var idToken = String(token.RootElement, "id_token") ?? "";
            var subject = await VerifyIdentityAsync(idToken, keys, nonce, clientId, ct);
            if (previous is not null && !string.Equals(previous.Subject, subject, StringComparison.Ordinal))
                throw new InvalidOperationException("L'account autorizzato è diverso da quello associato al profilo scelto.");
            if (previous is null)
                profile.SaveNew(new ProfileStore.Registration(clientId, subject));

            var scope = String(token.RootElement, "scope")?.Split(' ') ?? [];
            if (!scope.Contains("chatgpt.tokens.use.direct") || !scope.Contains("resource.invoke") ||
                session.Access.Length == 0 || !string.Equals(String(token.RootElement, "token_type"),
                    "Bearer", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Il piano ChatGPT non è autorizzato. Riprova con --consent per rivedere il consenso.");
            return session;
        }
        catch
        {
            await RevokeAsync(session);
            throw;
        }
    }

    private async Task<(JsonDocument Token, string ClientId, string Nonce)> ExchangeCodeAsync(string host, string? client,
        bool consent, Func<Uri, Task> openBrowser, CancellationToken ct)
    {
        for (var attemptNumber = 0; ; attemptNumber++)
        {
            var state = Encode(RandomNumberGenerator.GetBytes(32));
            var nonce = Encode(RandomNumberGenerator.GetBytes(32));
            var verifier = Encode(RandomNumberGenerator.GetBytes(48));
            var attempt = await CallbackAsync(host, client, nonce, state, verifier, consent, openBrowser, ct);
            using var request = new HttpRequestMessage(HttpMethod.Post, Issuer + "/api/accounts/oauth/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["code"] = attempt.Code,
                    ["client_id"] = attempt.ClientId,
                    ["code_verifier"] = verifier,
                    ["redirect_uri"] = attempt.Address,
                    ["resource"] = Resource
                })
            };
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            try
            {
                await RequireSuccessAsync(response, "Scambio OAuth", ct);
                return (await ReadContentAsync(response, ct), attempt.ClientId, nonce);
            }
            catch (OpenAiHttpException failure) when (failure.Code == "invalid_grant" && attemptNumber == 0)
            {
                client = attempt.ClientId;
                Console.WriteLine("Riapro l’autorizzazione ChatGPT con un nuovo codice.");
            }
        }
    }

    private static async Task<Authorization> CallbackAsync(string host, string? savedClient, string nonce,
        string state, string verifier, bool consent, Func<Uri, Task> openBrowser, CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(server =>
        {
            // The one-shot OAuth listener must never inherit additional configured endpoints.
            server.Configure(new ConfigurationBuilder().Build(), reloadOnChange: false);
            server.Listen(IPAddress.Loopback, 0);
        });
        builder.Logging.ClearProviders();
        await using var callback = builder.Build();
        var result = new TaskCompletionSource<(string Code, string ClientId)>(TaskCreationOptions.RunContinuationsAsynchronously);
        callback.MapGet("/auth/callback", async context =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.ContentType = "text/plain; charset=utf-8";
            var query = context.Request.Query;
            if (query["state"].Count != 1 || !MatchesSecret(query["state"]!, state))
            {
                context.Response.StatusCode = 400;
                await context.Response.WriteAsync("Richiesta di autorizzazione non valida.");
                return;
            }

            var client = query.TryGetValue("client_id", out var submittedClient) ? submittedClient.ToString() : savedClient;
            if (query.ContainsKey("error"))
            {
                await context.Response.WriteAsync("Autorizzazione interrotta. Puoi chiudere questa scheda.");
                result.TrySetException(new InvalidOperationException("L'autorizzazione ChatGPT è stata interrotta."));
                return;
            }
            var code = query["code"].ToString();
            if (query["code"].Count != 1 || query["client_id"].Count > 1 || code.Length is 0 or > 4096 ||
                !SafeIdentifier(client) || client == DynamicClient || savedClient is not null && savedClient != client)
            {
                context.Response.StatusCode = 400;
                await context.Response.WriteAsync("Risposta di autorizzazione non valida.");
                result.TrySetException(new InvalidOperationException("Dati dell'autorizzazione ChatGPT incompleti."));
                return;
            }
            await context.Response.WriteAsync("Risposta ricevuta. Puoi chiudere questa scheda e tornare al terminale.");
            result.TrySetResult((code, client!));
        });

        await callback.StartAsync(ct);
        var address = callback.Urls.Single().TrimEnd('/') + "/auth/callback";
        var url=AuthorizeUrl(host,savedClient,nonce,state,verifier,consent,address);
        await openBrowser(new Uri(url));
        var (code, clientId) = await result.Task.WaitAsync(ct);
        return new Authorization(code, clientId, address);
    }

    private static string AuthorizeUrl(string host,string? savedClient,string nonce,string state,
        string verifier,bool consent,string address)
    {
        var fields = new Dictionary<string, string>
        {
            ["client_id"] = savedClient ?? DynamicClient,
            ["ext_agent_host_id"] = host,
            ["redirect_uri"] = address,
            ["response_type"] = "code",
            ["scope"] = Scopes,
            ["resource"] = Resource,
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge_method"] = "S256",
            ["code_challenge"] = Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
        };
        if (savedClient is null)
            fields["agent_name_hint"] = "MoscoGame";
        if (consent && savedClient is not null)
            fields["prompt"] = "consent";
        var url = Issuer + "/api/accounts/authorize?" +
            string.Join('&', fields.Select(field => $"{field.Key}={Uri.EscapeDataString(field.Value)}"));

        return url;
    }

    private static Task OpenBrowserAsync(Uri url)
    {
        Console.WriteLine("Continue with ChatGPT · Scegli nel browser se autorizzare l'uso del piano.");
        try
        {
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception failure) when (failure is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Console.WriteLine("Apri questo indirizzo nel browser dello stesso dispositivo.");
            Console.WriteLine(url);
        }
        return Task.CompletedTask;
    }

    private async Task<string> VerifyIdentityAsync(string jwt, string jwks, string nonce, string client, CancellationToken ct)
    {
        var segments = jwt.Split('.');
        if (segments.Length != 3 || jwt.Length > 24 * 1024)
            throw new InvalidOperationException("Formato del token d'identità OAuth non valido.");

        try
        {
            using var header = JsonDocument.Parse(Decode(segments[0]), new JsonDocumentOptions { MaxDepth = 8 });
            var keyId = String(header.RootElement, "kid");
            if (String(header.RootElement, "alg") != "RS256" || string.IsNullOrEmpty(keyId))
                throw new InvalidOperationException("Il token d'identità OAuth usa una firma non supportata.");

            using var keyDocument = await ReadJsonAsync(jwks, ct);
            var keys = keyDocument.RootElement.GetProperty("keys");
            var key = keys.EnumerateArray().FirstOrDefault(candidate =>
                String(candidate, "kid") == keyId && String(candidate, "kty") == "RSA" &&
                String(candidate, "use") is null or "sig" && String(candidate, "alg") is null or "RS256");
            if (key.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("Chiave di firma OAuth non trovata.");
            using var rsa = RSA.Create();
            rsa.ImportParameters(new RSAParameters
            {
                Modulus = Decode(String(key, "n") ?? ""),
                Exponent = Decode(String(key, "e") ?? "")
            });
            var signed = Encoding.ASCII.GetBytes(segments[0] + "." + segments[1]);
            if (rsa.KeySize < 2048 || !rsa.VerifyData(signed, Decode(segments[2]), HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1))
                throw new InvalidOperationException("Firma del token d'identità OAuth non valida.");

            using var payload = JsonDocument.Parse(Decode(segments[1]), new JsonDocumentOptions { MaxDepth = 10 });
            var claims = payload.RootElement;
            var audience = claims.GetProperty("aud");
            var authorizedParty = String(claims, "azp");
            var matchingAudience = audience.ValueKind == JsonValueKind.String && audience.GetString() == client ||
                audience.ValueKind == JsonValueKind.Array &&
                audience.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String && item.GetString() == client) &&
                (audience.GetArrayLength() == 1 || authorizedParty == client);
            var subject = String(claims, "sub");
            var expiration = claims.GetProperty("exp").GetInt64();
            if (String(claims, "iss") != Issuer || !matchingAudience ||
                (authorizedParty is not null && authorizedParty != client) || string.IsNullOrWhiteSpace(subject) ||
                expiration <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() || !MatchesSecret(String(claims, "nonce") ?? "", nonce))
                throw new InvalidOperationException("Identità, client o scadenza del token OAuth non verificati.");
            return subject;
        }
        catch (Exception failure) when (failure is FormatException or CryptographicException or JsonException or KeyNotFoundException)
        {
            throw new InvalidOperationException("Il token d'identità OAuth non può essere verificato.");
        }
    }

    // The account catalog lists eligible models, not a quality score. Keep provider order for ties.
    private static (int Tier, int Major, int Minor, int Pro) Rank(string slug)
    {
        var tags = slug.ToLowerInvariant().Split('-');
        var general = Regex.Match(slug, @"\Agpt-(\d{1,3})(?:\.(\d{1,3}))?(?:o)?(?:-|\z)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!general.Success) return (0, 0, 0, 0);
        var tier = tags.Any(tag => tag is "mini" or "nano" or "lite" or "instant" or "flash" or "fast")
            ? 1 : tags.Contains("codex") ? 2 : 3;
        return (tier, int.Parse(general.Groups[1].Value), int.TryParse(general.Groups[2].Value, out var minor) ? minor : 0,
            tags.Contains("pro") ? 1 : 0);
    }

    internal async Task<string[]> SupportedModels(Session session,CancellationToken ct)
    {
        using var request = Authorized(HttpMethod.Get, Resource + "/models", session);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        await RequireSuccessAsync(response, "Elenco modelli", ct);
        // Model metadata can be much larger than an OAuth reply or a generated card.
        using var models = await ReadContentAsync(response, ct, 4 * 1024 * 1024);
        if (models.RootElement.ValueKind != JsonValueKind.Object ||
            !models.RootElement.TryGetProperty("models", out var items) || items.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("L'elenco dei modelli del piano ChatGPT non è disponibile.");
        var available = items.EnumerateArray().Where(item => String(item, "visibility") == "list")
            .Select(item => new { Slug = String(item, "slug"), Label = String(item, "display_name") })
            .Where(item => item.Slug is { Length: > 0 and <= 100 } slug &&
                slug.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') &&
                !slug.ToLowerInvariant().Split('-').Any(tag => tag is
                    "image" or "audio" or "tts" or "realtime" or "transcribe" or "embedding" or "moderation"))
            .ToArray();
        return available.Select(item=>item.Slug!).Distinct().OrderByDescending(Rank).ToArray();
    }

    internal async Task<string> SelectModelAsync(Session session, string? requested, CancellationToken ct)
    {
        var available=await SupportedModels(session,ct);
        var selected = requested is null ? available.FirstOrDefault() : available.FirstOrDefault(slug=>slug==requested);
        if (selected is null)
            throw new InvalidOperationException("Nessun modello corrispondente è disponibile per il piano autorizzato.");
        Console.WriteLine($"Modello selezionato {selected}.");
        return selected;
    }

    internal async Task<string> CompleteAsync(Session session, string model, string instructions, string user, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(75));
        using var request = Authorized(HttpMethod.Post, Resource + "/responses", session);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        request.Content = JsonContent.Create(new
        {
            model, instructions,
            input = new[] { new { role = "user", content = user } },
            store = false, stream = true
        });
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        await RequireSuccessAsync(response, "Generazione", deadline.Token);
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase))
            throw new PlanFailure("stream", "OpenAI non ha restituito un flusso di eventi.");

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(deadline.Token), Encoding.UTF8);
        var content = new StringBuilder();
        var eventData = new StringBuilder();
        var characters = 0;
        while (await reader.ReadLineAsync(deadline.Token) is { } line)
        {
            characters += line.Length;
            if (characters > JsonLimit || content.Length > 16 * 1024)
                throw new PlanFailure("size", "La risposta ChatGPT supera la dimensione prevista.");
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (eventData.Length > 0)
                    eventData.Append('\n');
                eventData.Append(line.AsSpan(line.Length > 5 && line[5] == ' ' ? 6 : 5));
                continue;
            }
            if (line.Length != 0 || eventData.Length == 0)
                continue;

            var data = eventData.ToString();
            if (data == "[DONE]")
                break;
            using var item = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 24 });
            eventData.Clear();
            switch (String(item.RootElement, "type"))
            {
                case "response.output_text.delta":
                    content.Append(String(item.RootElement, "delta"));
                    break;
                case "response.completed":
                    if (content.Length > 0)
                        return content.ToString();
                    throw new PlanFailure("empty", "ChatGPT ha completato la richiesta senza una carta.");
                case "response.failed":
                case "response.incomplete":
                case "error":
                    var failure = item.RootElement;
                    if (failure.TryGetProperty("response", out var nested) && nested.ValueKind == JsonValueKind.Object)
                        failure = nested;
                    var code = failure.TryGetProperty("error", out var err) ? String(err,"code") : String(failure,"code");
                    if (code == null && failure.TryGetProperty("incomplete_details", out var why))
                        code = String(why,"reason");
                    throw new PlanFailure("incomplete", "ChatGPT non ha completato la risposta.", code);
            }
        }
        throw new PlanFailure("incomplete", "Il flusso ChatGPT è terminato prima della conferma di completamento.");
    }

    internal async Task RevokeAsync(Session session)
    {
        if (session.Refresh.Length == 0)
            return;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var form = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["token"] = session.Refresh, ["token_type_hint"] = "refresh_token", ["client_id"] = session.Client
                });
                using var response = await http.PostAsync(session.Revocation, form, timeout.Token);
                if (response.IsSuccessStatusCode)
                    return;
                if ((int)response.StatusCode < 500)
                    break;
            }
            catch (Exception failure) when (failure is HttpRequestException or OperationCanceledException)
            {
                // Retry a transient network failure while the token is still in memory.
            }
            if (attempt == 0)
                await Task.Delay(300);
        }
        Console.Error.WriteLine("Revoca della sessione non confermata. Puoi scollegare MoscoGame dalle impostazioni ChatGPT.");
    }

    private async Task<JsonDocument> ReadJsonAsync(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        await RequireSuccessAsync(response, "Verifica dell'identità OpenAI", ct);
        return await ReadContentAsync(response, ct);
    }

    internal sealed class ReplyTooLarge() : InvalidOperationException("La risposta OpenAI supera la dimensione prevista.");

    private static async Task<JsonDocument> ReadContentAsync(HttpResponseMessage response, CancellationToken ct,
        int limit = JsonLimit)
    {
        if (response.Content.Headers.ContentLength > limit) throw new ReplyTooLarge();

        using var stream = await response.Content.ReadAsStreamAsync(ct);
        var data = new byte[Math.Min(16384, limit + 1)];
        var length = 0;
        while (true)
        {
            if (length == data.Length) Array.Resize(ref data, Math.Min(data.Length * 2, limit + 1));
            var count = await stream.ReadAsync(data.AsMemory(length), ct);
            if (count == 0) break;
            length += count;
            if (length > limit) throw new ReplyTooLarge();
        }
        return JsonDocument.Parse(data.AsMemory(0, length), new JsonDocumentOptions { MaxDepth = 24 });
    }

    private static async Task RequireSuccessAsync(HttpResponseMessage response, string activity, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
            return;

        string? error = null;
        try
        {
            using var body = await ReadContentAsync(response, ct);
            if (body.RootElement.ValueKind == JsonValueKind.Object && body.RootElement.TryGetProperty("error", out var value))
                error = value.ValueKind == JsonValueKind.String ? value.GetString() : String(value, "code");
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            // HTTP status still identifies failures with a non-JSON or oversized body.
        }

        var requestId = response.Headers.TryGetValues("x-request-id", out var ids) ? ids.FirstOrDefault() : null;
        var suffix = (SafeIdentifier(error) ? $" [{error}]" : "") + (SafeIdentifier(requestId) ? $" [richiesta {requestId}]" : "");
        var detail = (int)response.StatusCode switch
        {
            429 => " Limite di uso raggiunto. Controlla https://chatgpt.com/settings/usage.",
            401 or 403 => " Controlla piano, account e autorizzazione ChatGPT.",
            _ => ""
        };
        throw new OpenAiHttpException($"{activity}: OpenAI ha restituito HTTP {(int)response.StatusCode}.{suffix}{detail}", error,response.StatusCode);
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string uri, Session session)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Access);
        return request;
    }

    private static string IssuerEndpoint(JsonElement configuration, string name)
    {
        var value = String(configuration, name);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var endpoint) ||
            endpoint.GetLeftPart(UriPartial.Authority) != Issuer || endpoint.UserInfo.Length != 0)
            throw new InvalidOperationException("Endpoint della configurazione OAuth non verificato.");
        return endpoint.AbsoluteUri;
    }

    private static string? String(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool SafeIdentifier(string? value) =>
        value?.Length is > 0 and <= 200 && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');

    private static bool MatchesSecret(string submitted, string expected) =>
        submitted.Length == expected.Length && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(submitted), Encoding.UTF8.GetBytes(expected));

    internal static string Encode(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Decode(string value) =>
        Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + new string('=', (4 - value.Length % 4) % 4));

    private sealed record Authorization(string Code, string ClientId, string Address);

    internal sealed class OpenAiHttpException(string message, string? code, HttpStatusCode status) : InvalidOperationException(message)
    {
        internal string? Code { get; } = code;
        internal HttpStatusCode Status { get; } = status;
    }

    internal sealed record Session(string Client, string Access, string Refresh, string Revocation, DateTimeOffset Expires);
}
