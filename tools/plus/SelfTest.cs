using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using MoscoGame.Cards;

namespace MoscoGame.Plus;

internal static partial class SelfTest
{
    private const string Issuer = "https://auth.openai.com";
    private const string Resource = "https://api.openai.com/v1";
    private const string ClientId = "oaiapp_offline_test";
    private const string Access = "simulated-access";
    private const string Refresh = "simulated-refresh";
    private const string Scope = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
    private const string SongCandidate = """
        {"title":"Luna piena","artist":"Banda Blu","genre":"Pop","year":1995,"difficulty":3,
        "clues":["Un singolo.","Un gruppo italiano.","Suoni acustici.","Una notte.","Una fase lunare."],
        "facts":["Registrata a Roma."]}
        """;
    private const string Candidate = """
        {"game":"quiz","prompt":"Quanto fa due più tre?","answer":"cinque","variants":["5"],
         "forbidden":[],"explanation":"La somma di due e tre è cinque."}
        """;

    internal static async Task<int> RunAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var ct = timeout.Token;
            using var temporary = new TemporaryDirectory(Directory.CreateTempSubdirectory("moscogame-plus-").FullName);
            using var key = RSA.Create(2048);
            var provider = new SimulatedOpenAi(key);
            using var http = new HttpClient(provider);
            using var loopback = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
            var openAi = new OpenAiPlan(http);
            var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            var profilePath = Path.Combine(temporary.Path, "profilo.json");
            var profile = new ProfileStore(profilePath, $"urn:uuid:{Guid.NewGuid():D}", json);
            var states = new HashSet<string>();
            var nonces = new HashSet<string>();

            async Task CompleteInBrowser(Uri uri)
            {
                Check(uri.GetLeftPart(UriPartial.Path) == Issuer + "/api/accounts/authorize", "Endpoint di autorizzazione");
                var fields = QueryHelpers.ParseQuery(uri.Query);
                var redirect = new Uri(fields["redirect_uri"].ToString());
                Check(redirect.Scheme == "http" && redirect.Host == "127.0.0.1" && redirect.Port != 80 &&
                    redirect.AbsolutePath == "/auth/callback", "Callback loopback");
                Check(fields["ext_agent_host_id"] == profile.HostId && fields["code_challenge_method"] == "S256" &&
                    fields["scope"] == Scope && fields["resource"] == Resource && fields["response_type"] == "code",
                    "Parametri di autorizzazione");
                var isRegistration = provider.ExchangeAttempts == 0;
                if (isRegistration)
                    Check(fields["client_id"] == "dynamic_agent_client" && fields["agent_name_hint"] == "MoscoGame" &&
                        !fields.ContainsKey("prompt"), "Prima registrazione");
                else
                    Check(fields["client_id"] == ClientId && !fields.ContainsKey("agent_name_hint") &&
                        (provider.AllowPlan ? !fields.ContainsKey("prompt") : fields["prompt"] == "consent"),
                        "Nuovo tentativo con il client emesso");

                var state = fields["state"].ToString();
                var nonce = fields["nonce"].ToString();
                Check(state.Length > 0 && nonce.Length > 0 && states.Add(state) && nonces.Add(nonce), "State e nonce nuovi");
                provider.SetAuthorization(redirect.AbsoluteUri, nonce, fields["code_challenge"].ToString());
                var callback = new Dictionary<string, string?>
                {
                    ["code"] = $"simulated-code-{provider.ExchangeAttempts + 1}", ["state"] = "invalid"
                };
                if (isRegistration)
                    callback["client_id"] = ClientId;
                using var rejected = await loopback.GetAsync(QueryHelpers.AddQueryString(redirect.AbsoluteUri, callback), ct);
                Check(rejected.StatusCode == HttpStatusCode.BadRequest, "Rifiuto dello state errato");
                callback["state"] = state;
                using var accepted = await loopback.GetAsync(QueryHelpers.AddQueryString(redirect.AbsoluteUri, callback), ct);
                Check(accepted.IsSuccessStatusCode, "Callback valido");
            }

            var session = await openAi.SignInAsync(profile, consent: false, ct, CompleteInBrowser);
            Check(profile.Read() == new ProfileStore.Registration(ClientId, "simulated-subject") &&
                !File.ReadAllText(profilePath).Contains("simulated-refresh", StringComparison.Ordinal), "Registrazione senza token su disco");
            var model = await openAi.SelectModelAsync(session, requested: null, ct);
            Check(model == "gpt-6.10-pro", "Modello generale più recente fra quelli visibili");
            Check(await openAi.SelectModelAsync(session, "gpt-6.9", ct) == "gpt-6.9", "Modello esplicito");
            await RejectAsync(() => openAi.SelectModelAsync(session, "gpt-7", ct), "Nessun modello");
            var sampleCount = await TestCardsAsync(openAi, session, model, provider, json, temporary.Path, ct);
            await RejectAsync(() => openAi.CompleteAsync(session, model, "Prova", "Prova", ct), "prima della conferma");
            Check(await openAi.RenewIfDueAsync(session,ct) == session, "Rispetto della durata della sessione");
            session = await openAi.RenewIfDueAsync(session with { Expires = DateTimeOffset.UtcNow },ct);
            Check(session.Refresh == "rotated" && session.Access == "updated", "Rinnovo OAuth e rotazione");
            await openAi.RevokeAsync(session);

            provider.ExpectedRevocation = Refresh;
            provider.AllowPlan = false;
            await RejectAsync(() => openAi.SignInAsync(profile, consent: true, ct, CompleteInBrowser), "piano ChatGPT non è autorizzato");
            // Each editorial cycle has one draft and one review, even on a level mismatch.
            const int editorialCycles=15+13+10+3; // planned, direct, hard retries, sketch rejections
            Check(provider.ExchangeAttempts == 3 && provider.Responses == 2 * (sampleCount+editorialCycles) + 8 + 4 && provider.Revocations == 2,
                "Richieste di scambio, inferenza e revoca delle sessioni");

            provider.AllowPlan=true;
            await TestServerAsync(openAi,provider,temporary.Path,ct);
            Console.WriteLine($"Test locale superato. OAuth simulato, modello, {sampleCount} modalità, correzione, rifiuto e revoca prima della revisione.");
            return 0;
        }
        catch (Exception failure)
        {
            Console.Error.WriteLine($"Test locale fallito. {failure.Message}");
            return 1;
        }
    }

    private static async Task<int> TestCardsAsync(OpenAiPlan plan, OpenAiPlan.Session session, string model,
        SimulatedOpenAi provider, JsonSerializerOptions json, string directory, CancellationToken ct)
    {
        const string draft = "bozza malformata da riparare";
        var samples = new Dictionary<string, string>
        {
            ["songbook"] = SongCandidate,
            ["people"] = """
                {"people":[{"name":"Stella Verde","aliases":["Verde"],"category":"Teatro","nationality":"Italia",
                "era":"Anni 90","difficulty":2,"profession":"Attrice","birthYear":1970,"biography":"Recita a teatro.",
                "works":[],"facts":["Dirige una compagnia."],"clues":["Uno","Due","Tre","Quattro","Cinque"]}]}
                """,
            ["sketch"] = """
                {"game":"sketch","answer":"Mela","variants":["Mele"],"review":"Foglia alla fine.",
                "ink":[[0,6,400,250,120,110,0],[0,7,400,145,423,65],[3,8,418,92,450,60,500,65,521,80],[3,8,521,80,480,100,450,110,418,92]]}
                """,
            ["quiz"] = Candidate,
            ["words"] = """
                {"game":"words","cards":[
                 {"game":"words","prompt":"Mela","answer":"Mela","forbidden":["frutto","rossa","albero","succo","buccia"]},
                 {"game":"words","prompt":"Bicicletta","answer":"Bicicletta","forbidden":["ruote","pedali","casco","strada","sellino"]}]}
                """,
            ["draw"] = """{"game":"draw","prompt":"Ombrello","answer":"Ombrello","explanation":"Arco, manico e gocce di pioggia."}""",
            ["lips"] = """{"game":"lips","prompt":"","answer":"Buona mattina"}""",
            ["discover"] = """{"game":"discover","prompt":"In cucina","answer":"Aspetta che bolla"}""",
            ["echoSong"] = """{"title":"Nuvole","artist":"Banda Blu"}""",
            ["mime"] = """{"game":"mime","answer":"Fare la pizza","explanation":"Mimare senza parole."}""",
            ["guillotine"] = """{"game":"guillotine","answer":"Bianco","items":["Neve","Vino","Bandiera","Capelli","Foglio"],"explanation":"Un colore condiviso."}""",
            ["person"] = """{"game":"person","answer":"Marie Curie","items":["Nacqui a Varsavia","Studiai a Parigi","Studiai la radioattività","Contribuii a isolare il radio","Ricevetti due Nobel"],"explanation":"Nobel 1903 e 1911."}""",
            ["order"] = """{"game":"order","prompt":"Ordina per distanza crescente dal Sole.","items":["Mercurio","Venere","Terra","Marte"],"answer":"Mercurio → Venere → Terra → Marte","explanation":"Primi quattro pianeti del Sistema solare."}"""
        };
        foreach (var (game, final) in samples)
        {
            var job = PlanJob.Local(game, "Tema del turno") with
            {
                Difficulty = 3, Audience = "Generazione X", AdultsOnly = true, ExplicitContent = true,
                Instructions = "Contesto personalizzato\nPer questa partita",
                Model = game=="words" ? model : "",
                Songbook = game=="songbook"?new SongRequest(model,["Brezza"]):null,
                Sketch = game=="sketch"?new SketchRequest("",["Pera"],false):null,
                People = game=="people"?new PeopleRequest(1,["Nome precedente"],""):null,
                Choices = []
            };
            provider.Outputs.Enqueue(draft);
            provider.Outputs.Enqueue("{\"valid\":true,\"card\":" + final + "}");
            var initial = provider.Responses;
            var card = await CardDraft.GenerateAsync(plan, session, model, job, json, ct);
            Check(provider.Responses == initial + 2 && provider.Outputs.Count == 0, "Due chiamate per prova");
            for (var index = initial; index < initial + 2; index++)
            {
                var (instructions, user) = provider.Inputs[index];
                Check(instructions == (index == initial ? PlanCards.GenerationPrompt(game) : PlanCards.ReviewPrompt(game)),
                    "Vincoli di generazione e revisione separati");
                using var payload = JsonDocument.Parse(user);
                var p = payload.RootElement;
                if (index != initial)
                    Check(p.GetProperty("validation").GetArrayLength()>0, "Diagnosi bozza malformata per "+game);
                if (game == "songbook")
                    Check(p.GetProperty("exclude")[0].GetString()=="Brezza" && !p.TryGetProperty("model",out _) &&
                        instructions.Contains("clues") && instructions.Contains("facts") && !instructions.Contains(job.Instructions),
                        "Esclusioni e vincoli della canzone in entrambi i messaggi");
                Check(p.GetProperty("game").GetString() == game && p.GetProperty("topic").GetString() == job.Topic &&
                    p.GetProperty("audience").GetString() == job.Audience && p.GetProperty("difficulty").GetInt32() == 3 &&
                    p.GetProperty("explicitContent").GetBoolean() && p.GetProperty("adultsOnly").GetBoolean() &&
                    p.GetProperty("instructions").GetString() == job.Instructions &&
                    p.GetProperty("choices").GetArrayLength() == job.Choices.Length &&
                    p.GetProperty("draft").GetString() == (index == initial ? null : draft) &&
                    !p.TryGetProperty("id", out _) && !p.TryGetProperty("model", out _),
                    "Parametri e bozza integrali, senza identificativi interni");
            }
            if (game == "songbook")
                Check(card.GetProperty("title").GetString()=="Luna piena" && card.GetProperty("clues").GetArrayLength()==5 &&
                    card.GetProperty("facts").GetArrayLength()==1 && card.EnumerateObject().Count()==7,
                    "Solo la scheda canzone revisionata");
            if (game == "words")
            {
                var cards = card.GetProperty("cards").EnumerateArray().Select(c=>CardService.ParseImport(c.GetRawText())).ToList();
                Check(cards.Select(c=>c.Answer).SequenceEqual(["Mela","Bicicletta"]), "Mazzo completo e importabile dopo la revisione");
            }
            if (game == "quiz")
            {
                var output = Path.Combine(directory, "carta.json");
                ProfileStore.WriteProtected(output, JsonSerializer.Serialize(card, json));
                Check(CardService.ParseImport(File.ReadAllText(output)).Answer == "cinque", "Importazione della correzione");
            }
        }

        var wordJob = PlanJob.Local("words","Oggetti") with { Words = new WordRequest(2, ["Pera"]) };
        var partlyBad = samples["words"].Replace("ruote", "pedali");
        provider.Outputs.Enqueue(partlyBad);
        provider.Outputs.Enqueue("{\"valid\":true,\"card\":" + partlyBad + "}");
        var partialWords = await CardDraft.GenerateAsync(plan,session,model,wordJob,json,ct);
        using (var revision = JsonDocument.Parse(provider.Inputs[^1].Input))
        {
            var review = revision.RootElement;
            Check(review.GetProperty("validation")[0].GetString()!.Contains("Carta 2") &&
                review.GetProperty("count").GetInt32()==2 && review.GetProperty("exclude")[0].GetString()=="Pera",
                "Revisione del gruppo con posizione dell’errore ed esclusioni");
        }
        Check(PlanCards.ParseDeck("words",partialWords.GetRawText()).Single().Answer=="Mela" &&
            !partialWords.GetRawText().Contains("Bicicletta"),"Solo la parte valida della revisione");
        provider.Outputs.Enqueue(samples["words"]);
        provider.Outputs.Enqueue("""{"valid":false}""");
        await RejectAsync(()=>CardDraft.GenerateAsync(plan,session,model,wordJob,json,ct),"respinto");
        provider.Outputs.Enqueue(samples["words"]);
        provider.Outputs.Enqueue("""{"valid":true,"card":{"game":"words","answer":"Mela","forbidden":["frutto"]}}""");
        var wordTrace = new PlanTrace { Model=model };
        try
        {
            await CardDraft.GenerateAsync(plan,session,model,wordJob,json,ct,trace:wordTrace);
            throw new Exception("Recuperata indebitamente la bozza non revisionata");
        }
        catch (WordValidationException ex)
        {
            var diagnostic=wordTrace.Finish(ex);
            Check(diagnostic.Matches(model,false) && diagnostic.WordIssue==new WordIssue(1,"terms") &&
                !diagnostic.Describe().Contains("Mela"),"Diagnostica senza soluzione");
        }

        var songJob = PlanJob.Local("songbook","Pop anni Novanta") with { Difficulty=3 };
        await RejectAsync(() => CardDraft.GenerateAsync(plan,session,model,songJob,json,ct),"Richiesta canzone");
        provider.Outputs.Enqueue(samples["songbook"]);
        provider.Outputs.Enqueue("{\"valid\":true,\"card\":" + samples["songbook"] + "}");
        await RejectAsync(() => CardDraft.GenerateAsync(plan,session,model,
            songJob with { Songbook=new SongRequest(model,["Luna piena"]) },json,ct),"esclusioni");
        provider.Outputs.Enqueue(samples["sketch"]);
        provider.Outputs.Enqueue("Una mela");
        var blind=PlanJob.Local("sketch","Tema privato") with { Sketch=new SketchRequest("",[],true) };
        var inspected=await CardDraft.GenerateAsync(plan,session,model,blind,json,ct);
        Check(inspected.GetProperty("review").GetString()!.Contains("Una mela"),"Riconoscimento senza risposta");
        var quiz = PlanJob.Local("quiz", "Calcolo");
        await RejectAsync(() => CardDraft.GenerateAsync(plan, session, model,
            quiz with { ExplicitContent = true }, json, ct), "Parametri");
        provider.Outputs.Enqueue(Candidate);
        provider.Outputs.Enqueue("""{"valid":true}""");
        await RejectAsync(() => CardDraft.GenerateAsync(plan, session, model, quiz, json, ct), "revisione automatica");
        foreach(var unsupported in new[]{"morph","portrait","music"})
            await RejectAsync(() => CardDraft.GenerateAsync(plan,session,model,
                quiz with { Game=unsupported },json,ct),"Parametri");
        await RejectAsync(() => CardDraft.GenerateAsync(plan,session,model,
            quiz with { Model="non valido" },json,ct),"Modello");
        await RejectAsync(() => CardDraft.GenerateAsync(plan,session,model,
            quiz with { Model="altro-modello" },json,ct),"modello richiesto");
        // Even a very fast model must not trigger the second charge if the owner revoked the job.
        provider.Outputs.Enqueue(Candidate);
        var revoked = new RevokedJob();
        using var server = new HttpClient(revoked) { BaseAddress = new Uri("https://example.invalid") };
        var before = provider.Responses;
        await PlanConnector.PerformAsync(server, plan, session, model, quiz, ct);
        Check(provider.Responses == before + 1 && revoked.Polls == 1 && revoked.Results == 0,
            "Revoca rispettata fra generazione e revisione");
        await TestEditorialAsync(plan, session, model, provider, json, samples, ct);
        return samples.Count+1;
    }

    private sealed class RevokedJob : HttpMessageHandler
    {
        internal int Polls, Results;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath == "/api/chat/poll")
            {
                using var data = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                if (data.RootElement.GetProperty("protocol").GetInt32() == 2 &&
                    data.RootElement.GetProperty("model").GetString() == "gpt-6.10-pro")
                    Polls++;
            }
            else Results++;
            return new HttpResponseMessage(HttpStatusCode.Conflict);
        }
    }

    private static void Check(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException(description);
    }

    private static async Task RejectAsync(Func<Task> action, string message)
    {
        try
        {
            await action();
        }
        catch (InvalidOperationException failure) when (failure.Message.Contains(message, StringComparison.Ordinal))
        {
            return;
        }
        throw new InvalidOperationException($"Errore atteso: {message}");
    }

    private sealed record TemporaryDirectory(string Path) : IDisposable
    {
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private sealed class SimulatedOpenAi(RSA key) : HttpMessageHandler
    {
        private string redirect = "";
        private string nonce = "";
        private string challenge = "";
        internal string ExpectedModel { get; set; } = "gpt-6.10-pro";
        internal string ExpectedBearer { get; set; } = Access;
        internal bool AllowPlan { get; set; } = true;
        internal string ExpectedRevocation { get; set; } = "rotated";
        internal bool RejectGrant { get; set; }
        internal int CatalogPadding { get; set; }
        internal int ExchangeAttempts { get; private set; }
        internal HttpResponseMessage? NextReply { get; set; }
        internal int Responses => Inputs.Count;
        internal List<(string Instructions, string Input)> Inputs { get; } = [];
        internal Queue<string> Outputs { get; } = new();
        internal int Revocations { get; private set; }

        internal void SetAuthorization(string redirectUri, string nonceValue, string pkceChallenge)
        {
            redirect = redirectUri;
            nonce = nonceValue;
            challenge = pkceChallenge;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            switch (request.Method.Method + " " + request.RequestUri!.AbsoluteUri)
            {
                case "GET " + Issuer + "/.well-known/openid-configuration":
                    return Json(new { issuer = Issuer, jwks_uri = Issuer + "/.well-known/jwks.json",
                        revocation_endpoint = Issuer + "/api/accounts/oauth/revoke" });
                case "GET " + Issuer + "/.well-known/jwks.json":
                    var publicKey = key.ExportParameters(includePrivateParameters: false);
                    return Json(new { keys = new[] { new { kid = "offline", kty = "RSA", alg = "RS256", use = "sig",
                        n = OpenAiPlan.Encode(publicKey.Modulus!), e = OpenAiPlan.Encode(publicKey.Exponent!) } } });
                case "POST " + Issuer + "/api/accounts/oauth/token":
                    var tokenForm = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct));
                    if (tokenForm["grant_type"] == "refresh_token")
                    {
                        Check(tokenForm["client_id"] == ClientId && tokenForm["refresh_token"] == Refresh &&
                            tokenForm["resource"] == Resource && !tokenForm.ContainsKey("scope"), "Rinnovo del profilo");
                        return Json(new { access_token = "updated", refresh_token = "rotated", expires_in = 3600,
                            token_type = "Bearer", scope = Scope });
                    }
                    ExchangeAttempts++;
                    Check(tokenForm["client_id"] == ClientId && tokenForm["grant_type"] == "authorization_code" &&
                        tokenForm["code"] == $"simulated-code-{ExchangeAttempts}" && tokenForm["redirect_uri"] == redirect &&
                        tokenForm["resource"] == Resource && !tokenForm.ContainsKey("client_secret"), "Scambio del codice");
                    Check(challenge == OpenAiPlan.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(tokenForm["code_verifier"].ToString()))),
                        "Verifica PKCE");
                    if (ExchangeAttempts == 1 || RejectGrant)
                        return new HttpResponseMessage(HttpStatusCode.BadRequest)
                            { Content = JsonContent.Create(new { error = "invalid_grant" }) };
                    return Json(new { id_token = CreateIdToken(), access_token = Access, refresh_token = Refresh,
                        token_type = "Bearer", scope = AllowPlan ? Scope : "openid profile email offline_access" });
                case "GET " + Resource + "/models":
                    CheckBearer(request);
                    return Json(new { metadata = new string('x', CatalogPadding), models = new[] { "gpt-7","gpt-8-mini","gpt-6.9","gpt-6.10","gpt-6.10-pro","gpt-8-image" }
                        .Select(slug => new { visibility = slug == "gpt-7" ? "hidden" : "list", slug, display_name = slug, supported_reasoning_levels = new[] {
                            new { effort="high" }, new { effort="testo riservato" } } }) });
                case "POST " + Resource + "/responses":
                    CheckBearer(request);
                    Check(request.Content?.Headers.ContentType?.ToString() == "application/json" &&
                        request.Content.Headers.ContentLength is > 0 &&
                        request.Headers.Accept.Any(x => x.MediaType == "text/event-stream"), "Invio JSON con lunghezza nota");
                    using (var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)))
                    {
                        var input = body.RootElement;
                        Check(input.GetProperty("model").GetString() == ExpectedModel && !input.GetProperty("store").GetBoolean() &&
                            input.GetProperty("stream").GetBoolean() && input.GetProperty("input")[0].GetProperty("role").GetString() == "user" &&
                            input.TryGetProperty("instructions", out _), "Contratto Responses");
                        var content=input.GetProperty("input")[0].GetProperty("content");
                        if(content.ValueKind==JsonValueKind.Array)
                        {
                            Check(content.GetArrayLength()==2 &&
                                (content[0].GetProperty("text").GetString()=="Cosa vedi?" ||
                                    content[0].GetProperty("text").GetString()=="""{"audience":"Famiglie"}""") &&
                                content[1].GetProperty("image_url").GetString()!.StartsWith("data:image/png;base64,iVBOR") &&
                                !body.RootElement.GetRawText().Contains("Tema privato"),"Solo PNG generato e domanda neutra");
                            var bytes=Convert.FromBase64String(content[1].GetProperty("image_url").GetString()!.Split(',')[1]);
                            var height=System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20,4));
                            Check(height==(content[0].GetProperty("text").GetString()=="Cosa vedi?"?480:1456),
                                "In revisione editoriale tre istanti del disegno in un solo PNG");
                        }
                        Inputs.Add((input.GetProperty("instructions").GetString()!,
                            content.ValueKind==JsonValueKind.String ? content.GetString()! : "Immagine"));
                    }
                    if (NextReply is {} reply) { NextReply=null; return reply; }
                    return Outputs.TryDequeue(out var output) ? Events(output, completed: true) : Events(Candidate, completed: false);
                case "POST " + Issuer + "/api/accounts/oauth/revoke":
                    var revokeForm = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct));
                    Check(revokeForm["client_id"] == ClientId && revokeForm["token"] == ExpectedRevocation &&
                        revokeForm["token_type_hint"] == "refresh_token", "Revoca della sessione");
                    Revocations++;
                    return new HttpResponseMessage(HttpStatusCode.OK);
                default:
                    throw new InvalidOperationException("Richiesta inattesa al servizio simulato.");
            }
        }

        private string CreateIdToken()
        {
            var header = OpenAiPlan.Encode(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", kid = "offline" }));
            var payload = OpenAiPlan.Encode(JsonSerializer.SerializeToUtf8Bytes(new { iss = Issuer, aud = ClientId, nonce,
                sub = "simulated-subject", exp = DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds() }));
            var data = $"{header}.{payload}";
            var signature = key.SignData(Encoding.ASCII.GetBytes(data), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return $"{data}.{OpenAiPlan.Encode(signature)}";
        }

        private void CheckBearer(HttpRequestMessage request) => Check(AllowPlan &&
            request.Headers.Authorization?.Scheme == "Bearer" && request.Headers.Authorization.Parameter == ExpectedBearer,
            "Token OAuth applicato quando il piano è autorizzato");

        private static HttpResponseMessage Json<T>(T payload) => new(HttpStatusCode.OK) { Content = JsonContent.Create(payload) };

        private static HttpResponseMessage Events(string output, bool completed)
        {
            var halfway = output.Length / 2;
            static string Event(string delta) => $"event: response.output_text.delta\ndata: {JsonSerializer.Serialize(new
                { type = "response.output_text.delta", delta })}\n\n";
            var events = Event(output[..halfway]) + Event(output[halfway..]);
            events += completed ? "data: {\"type\":\"response.completed\"}\n\n" : "data: [DONE]\n\n";
            return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(events, Encoding.UTF8, "text/event-stream") };
        }
    }
}
