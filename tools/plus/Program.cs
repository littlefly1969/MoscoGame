using System.Text.Json;
using System.Text.RegularExpressions;
using MoscoGame.Plus;

if (args is ["serve"]) return await ServerHost.Run();

if (args is ["--self-test"])
    return await SelfTest.RunAsync();

if (args.Length == 0 || args.Contains("--help"))
{
    Console.WriteLine("""
        MoscoGame · prepara una carta con il tuo piano ChatGPT
        Uso: MoscoGame.Plus <quiz|words|draw|lips|discover> "<tema>" <uscita.json> [profilo] [modello] [--consent]
        Collega una regia: MoscoGame.Plus connect https://dominio [profilo] [modello] [--consent]
        Verifica locale: MoscoGame.Plus --self-test
        Ogni carta richiede generazione e revisione con il piano ChatGPT. Usa la regia per musica, ritratti e trasformazione.
        Rivedi il file e importalo da Catalogo carte → Importa JSON in MoscoGame.
        """);
    return args.Length > 0 ? 0 : 2;
}

if (args is ["connect", ..])
    return await PlanConnector.RunAsync(args[1..]);

var values = args.Where(arg => arg != "--consent").ToArray();
if (values.Length is < 3 or > 5 || values[0] is not ("quiz" or "words" or "draw" or "lips" or "discover") ||
    values[1].Trim().Length is < 1 or > 300 || !values[2].EndsWith(".json", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Indica prova, tema di 1–300 caratteri e percorso JSON. Usa --help.");
    return 2;
}
var profile = values.Length >= 4 ? values[3] : "personale";
if (!Regex.IsMatch(profile, @"\A[a-zA-Z0-9_-]{1,32}\z"))
{
    Console.Error.WriteLine("Il nome del profilo può contenere solo lettere, cifre, trattini e trattini bassi.");
    return 2;
}

using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(8));
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};
using var http = new HttpClient(new HttpClientHandler
{
    AllowAutoRedirect = false,
    UseCookies = false
}) { Timeout = TimeSpan.FromSeconds(80) };

try
{
    var output = Path.GetFullPath(values[2]);
    if (File.Exists(output))
        throw new InvalidOperationException("Il file di uscita esiste già.");
    if (!Directory.Exists(Path.GetDirectoryName(output)))
        throw new InvalidOperationException("La cartella del file di uscita non esiste.");

    var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    var settings = ProfileStore.Open(profile, json);
    var openAi = new OpenAiPlan(http);
    var session = await openAi.SignInAsync(settings, args.Contains("--consent"), cancellation.Token);
    try
    {
        Console.WriteLine($"Profilo {profile} · uso del piano ChatGPT. Gestisci l'uso su https://chatgpt.com/settings/usage");
        var game = values[0];
        var topic = values[1].Trim();
        var model = await openAi.SelectModelAsync(session, values.Length == 5 ? values[4] : null, cancellation.Token);
        var card = await CardDraft.GenerateAsync(openAi, session, model, PlanJob.Local(game, topic), json, cancellation.Token);
        cancellation.Token.ThrowIfCancellationRequested();

        // File import accepts one card. The connector sends the entire reviewed deck to the game.
        if (game == "words" && card.TryGetProperty("cards", out var deck)) card = deck[0];
        var content = JsonSerializer.Serialize(card, new JsonSerializerOptions(json) { WriteIndented = true });
        ProfileStore.WriteProtected(output, content);
        Console.WriteLine($"Carta salvata in {output}. Rivedila e usa Catalogo carte → Importa JSON.");
        return 0;
    }
    finally
    {
        await openAi.RevokeAsync(session);
    }
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Operazione interrotta o tempo disponibile esaurito.");
}
catch (InvalidOperationException failure)
{
    Console.Error.WriteLine(failure.Message);
}
catch (JsonException)
{
    Console.Error.WriteLine("La risposta ricevuta non rispetta il formato JSON richiesto.");
}
catch (HttpRequestException)
{
    Console.Error.WriteLine("Impossibile raggiungere il servizio OpenAI.");
}
catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine("Impossibile leggere il profilo o scrivere la carta nel percorso indicato.");
}
return 1;
