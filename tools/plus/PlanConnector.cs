using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MoscoGame.Cards;

namespace MoscoGame.Plus;

// Separate HTTP clients prevent a game server from receiving OpenAI credentials
// and vice versa. The only server-provided inputs are bounded card parameters.
internal static class PlanConnector
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 12 };
    private sealed record Owner(string Name);
    private sealed record Claim(PlanJob? Job);

    internal static async Task<int> RunAsync(string[] args)
    {
        var values = args.Where(x => x != "--consent").ToArray();
        var profile = values.Length > 1 ? values[1] : "personale";
        if (values.Length is < 1 or > 3 || !Uri.TryCreate(values[0], UriKind.Absolute, out var origin) ||
            origin.Scheme != "https" || origin.UserInfo != "" || origin.PathAndQuery != "/" || origin.Fragment != "" ||
            !Regex.IsMatch(profile, @"\A[a-zA-Z0-9_-]{1,32}\z"))
        {
            Console.Error.WriteLine("Uso: connect https://dominio [profilo] [modello] [--consent]");
            return 2;
        }
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        var ct = stop.Token;
        try
        {
            using var server = Client();
            server.BaseAddress = origin;
            Console.Write($"Codice personale MoscoGame per {origin.Authority} (input nascosto): ");
            server.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ReadSecret(ct));
            server.DefaultRequestHeaders.Add("X-Mosco","1");

            using var response = await server.GetAsync("/api/chat/owner", ct);
            RequireSuccess(response);
            var owner = await response.Content.ReadFromJsonAsync<Owner>(Json, ct);
            if (owner?.Name is not { Length: > 0 and <= 32 } || owner.Name.Any(char.IsControl))
                throw new InvalidOperationException("Nome dell'organizzatore non valido.");
            Console.WriteLine($"Regia {origin.Authority} · utente {owner.Name} · profilo locale {profile}.");
            Console.WriteLine("La regia potrà richiedere carte con il tuo piano ChatGPT fino a Ctrl+C o alla revoca.");
            Console.WriteLine("Ogni ciclo usa due richieste sul tuo piano, per generare e poi verificare la bozza.");
            Console.WriteLine("OpenAI riceve le preferenze di gioco e, per la musica, titoli, artisti e identificativi temporanei.");
            Console.WriteLine("Per i lotti invii anche i riepiloghi da escludere e i temi pianificati. La verifica visiva invia il disegno senza soluzione e la platea.");
            Console.WriteLine("La regia riceve il nome del modello e la carta rivista. Non includere dati sensibili nei temi.");
            Console.WriteLine("Controlla i limiti su https://chatgpt.com/settings/usage");
            Console.Write("È la tua regia e vuoi collegarla? Scrivi SI per continuare: ");
            if (!string.Equals(Console.ReadLine()?.Trim(), "SI", StringComparison.OrdinalIgnoreCase)) return 0;

            using var provider = Client();
            provider.Timeout = TimeSpan.FromSeconds(120);
            var plan = new OpenAiPlan(provider);
            var settings = ProfileStore.Open(profile, Json);
            using var login = CancellationTokenSource.CreateLinkedTokenSource(ct);
            login.CancelAfter(TimeSpan.FromMinutes(8));
            var session = await plan.SignInAsync(settings,args.Contains("--consent"),login.Token);
            try
            {
                var model = await plan.SelectModelAsync(session, values.Length == 3 ? values[2] : null, ct);
                Console.WriteLine("Connettore pronto. Lascia aperta la finestra e genera dalla regia.");
                while (true)
                {
                    session = await plan.RenewIfDueAsync(session,ct);
                    using var poll = await server.PostAsJsonAsync("/api/chat/poll?editorial=true&individual=true", new { protocol = 2, model }, ct);
                    RequireSuccess(poll);
                    var claim = await poll.Content.ReadFromJsonAsync<Claim>(Json,ct);
                    if (claim?.Job is { } job)
                        await PerformAsync(server,plan,session,model,job,ct);
                    else
                        await Task.Delay(TimeSpan.FromSeconds(2),ct);
                }
            }
            finally { await plan.RevokeAsync(session); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return 0; }
        catch (InvalidOperationException failure) { Console.Error.WriteLine(failure.Message); }
        catch (Exception failure) when (failure is HttpRequestException or JsonException or OperationCanceledException
            or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine("Connettore interrotto. Verifica rete, origine HTTPS e profilo locale.");
        }
        return 1;
    }

    private static HttpClient Client() => new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = EditorialRequest.MaxJobBytes
    };

    private static string ReadSecret(CancellationToken ct)
    {
        var buffer = new StringBuilder();
        if (Console.IsInputRedirected) buffer.Append(Console.ReadLine());
        else
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Enter) break;
                if (key.Key == ConsoleKey.Backspace && buffer.Length > 0) buffer.Length--;
                else if (!char.IsControl(key.KeyChar) && buffer.Length < 44) buffer.Append(key.KeyChar);
            }
        }
        Console.WriteLine();
        if (buffer.Length != 43 || !buffer.ToString().All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
            throw new InvalidOperationException("Il codice MoscoGame deve avere 43 caratteri.");
        return buffer.ToString();
    }

    private static void RequireSuccess(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("Codice personale non valido o revocato. Controlla la regia.");
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"La regia ha restituito HTTP {(int)response.StatusCode}.");
    }

    internal static async Task PerformAsync(HttpClient server, OpenAiPlan plan, OpenAiPlan.Session session,
        string model, PlanJob job, CancellationToken ct)
    {
        if (!Guid.TryParseExact(job.Id, "N", out _))
            throw new InvalidOperationException("Identificativo della richiesta non valido.");

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(TimeSpan.FromSeconds(job.Editorial == null ? 85 : 230));
        var expired = false;

        async Task Heartbeat()
        {
            using var check = await server.PostAsJsonAsync("/api/chat/poll?editorial=true&individual=true", new { job.Id, protocol = 2, model }, stop.Token);
            if (check.StatusCode == HttpStatusCode.Conflict)
            {
                expired = true;
                stop.Cancel();
                throw new OperationCanceledException(stop.Token);
            }
            RequireSuccess(check);
        }

        // Check the lease immediately before the second call too, even for very fast drafts.
        var trace = new PlanTrace { Model = model };
        var operation = CardDraft.GenerateAsync(plan, session, model, job, Json, stop.Token, Heartbeat, trace);
        Exception? failure = null;
        JsonElement? card = null;
        try
        {
            while (!operation.IsCompleted)
            {
                if (await Task.WhenAny(operation, Task.Delay(2000, stop.Token)) == operation) break;
                await Heartbeat();
            }
            card = await operation;
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is InvalidOperationException or
            OperationCanceledException or JsonException or HttpRequestException or ArgumentException or FormatException or OverflowException)
        {
            failure = e;
        }
        finally
        {
            stop.Cancel();
            // Always observe cancelled inference before disposing its session.
            if (card == null) await ((Task)operation).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        if (expired) return;
        var report = trace.Finish(failure);
        if (failure != null) Console.Error.WriteLine(report.Describe());
        using var result = await server.PostAsJsonAsync("/api/chat/result",
            new { job.Id, card, model, reviewed = card.HasValue, report }, Json, ct);
        if (result.StatusCode != HttpStatusCode.Conflict) RequireSuccess(result);
    }
}
