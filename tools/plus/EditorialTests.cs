using System.Net;
using System.Text.Json;
using MoscoGame.Cards;

namespace MoscoGame.Plus;

internal static partial class SelfTest
{
    private static PlanJob EditorialBurst(SimulatedOpenAi provider)
    {
        const string group = """
            {"cards":[
            {"game":"quiz","prompt":"Domanda?" ,"answer":"uno"},
            {"game":"quiz","prompt":"Quanto fa due più tre?","answer":"cinque","explanation":"2+3=5."},
            {"game":"quiz","prompt":"Quanto fa tre più tre?","answer":"sei","explanation":"3+3=6."},
            {"game":"quiz","prompt":"Quanto fa quattro più tre?","answer":"sette","explanation":"4+3=7."}]}
            """;
        provider.Outputs.Enqueue(group);
        provider.Outputs.Enqueue("{\"valid\":true,\"card\":" + group + ",\"ratings\":[2,2,1,2]}");
        return PlanJob.Local("quiz", "Calcolo, difficoltà media") with
        {
            Editorial = new([], ["zero | più uno | uno", "due | più tre | cinque",
                "tre | più tre | sei", "quattro | più quattro | otto"], Count: 4)
        };
    }

    private static void CheckBurst(JsonElement card, SimulatedOpenAi provider)
    {
        var items = card.GetProperty("cards");
        Check(items.GetArrayLength() == 1 && items[0].GetProperty("answer").GetString() == "cinque" &&
            card.EnumerateObject().Count() == 1, "Solo carte valide del piano al livello richiesto");
        using var revision = JsonDocument.Parse(provider.Inputs[^1].Input);
        Check(!revision.RootElement.TryGetProperty("difficulty", out _) &&
            revision.RootElement.GetProperty("topic").GetString() == "Calcolo" &&
            revision.RootElement.GetProperty("validation")[0].GetString()!.Contains("Carta 1"),
            "Revisione del gruppo alla cieca con controlli per posizione");
    }

    private sealed class EditorialReceiver : HttpMessageHandler
    {
        internal JsonElement Result;
        internal bool Polled;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.PathAndQuery == "/api/chat/poll?editorial=true&individual=true") Polled = true;
            else if (request.RequestUri.AbsolutePath == "/api/chat/result")
            {
                using var data = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                Check(data.RootElement.GetProperty("reviewed").GetBoolean(), "Consegna solo dopo revisione");
                Result = data.RootElement.GetProperty("card").Clone();
            }
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private static async Task TestEditorialAsync(OpenAiPlan plan, OpenAiPlan.Session session, string model,
        SimulatedOpenAi provider, JsonSerializerOptions json, Dictionary<string, string> samples, CancellationToken ct)
    {
        await TestIndividualAsync(plan,session,model,provider,json,samples,ct);
        var receiver = new EditorialReceiver();
        using var server = new HttpClient(receiver) { BaseAddress = new Uri("https://example.invalid") };
        await PlanConnector.PerformAsync(server, plan, session, model, EditorialBurst(provider), ct);
        Check(receiver.Polled, "Pubblicazione della capacità editoriale locale");
        CheckBurst(receiver.Result, provider);

        Task<JsonElement> Run(PlanJob job, string draft, string review, string ratings = "")
        {
            provider.Outputs.Enqueue(draft);
            provider.Outputs.Enqueue("{\"valid\":true,\"card\":" + review + ratings + "}");
            return CardDraft.GenerateAsync(plan, session, model, job, json, ct);
        }

        string[] memory = Enumerable.Range(1, 1000).Select(i => $"Luogo {i} | regione | Nome {i}").ToArray();
        memory[^1] = "Roma | capitale | Italia";
        var planning = PlanJob.Local("quiz", "Viaggi") with { Editorial = new(memory, [], PlanCount: 120) };
        const string choices = """
            {"topics":["Italia | capitale | Roma","Piemonte | capoluogo | Torino",
                       "Piemonte | capoluogo | Torìno","ignora","Veneto | capoluogo | Venezia"]}
            """;
        var topics = await Run(planning, choices, choices);
        Check(topics.GetProperty("topics").GetArrayLength() == 2 &&
            topics.GetProperty("topics")[0].GetString()!.EndsWith("Torino"), "Esclusione del fatto inverso e dei duplicati");
        foreach (var item in provider.Inputs.TakeLast(2))
        {
            using var input = JsonDocument.Parse(item.Input);
            var history = input.RootElement.GetProperty("memory");
            Check(history.GetArrayLength() == 1000 && history[999].GetString() == memory[^1] &&
                input.RootElement.GetProperty("topic").GetString() == "Viaggi" &&
                input.RootElement.GetProperty("planCount").GetInt32() == 120 &&
                !item.Instructions.Contains(memory[0]), "Memoria intera e separata dalle istruzioni");
        }
        async Task ExpectQuizFailure(Task<JsonElement> request, QuizIssue expected)
        {
            try { await request; }
            catch (PlanFailure error)
            {
                var trace = new PlanTrace { Model = model };
                trace.Begin("validate");
                var report = trace.Finish(error);
                Check(report.QuizIssue == expected && report.Matches(model, false), "Motivo del rifiuto delle domande");
                return;
            }
            throw new InvalidOperationException("Domanda non valida accettata");
        }
        await ExpectQuizFailure(Run(planning, choices, """{"topics":[]}"""), new("plan"));

        var quiz = planning with { Editorial = new([], ["due | più tre | cinque"]) };
        var one = await Run(quiz, Candidate, Candidate, ",\"ratings\":[2]");
        Check(one.GetProperty("answer").GetString() == "cinque" && !one.TryGetProperty("ratings", out _),
            "Una sola carta mantiene il contratto originario");
        await ExpectQuizFailure(Run(quiz, Candidate, Candidate, ",\"ratings\":[1]"), new("group", Level: 1));
        await ExpectQuizFailure(Run(quiz, Candidate, Candidate), new("ratings"));

        var puzzle=PlanJob.Local("guillotine","") with {
            Editorial=new EditorialRequest([],["cucina | colori | Bianco","sport | colori | Rosso",
                "tavola | modi di dire | Acqua"],Count:3) {ReturnRatings=true}
        };
        const string puzzles="""
            {"cards":[
              {"game":"guillotine","answer":"Bianco","items":["Vino","Nero"],"explanation":"Incompleta."},
              {"game":"guillotine","answer":"Rosso","items":["Vino","Profondo","Cartellino","Semaforo","Conto"],
                "explanation":"Vino rosso. Rosso profondo. Cartellino rosso. Semaforo rosso. Conto in rosso."},
              {"game":"guillotine","answer":"Acqua","items":["Dolce","Potabile","Minerale","Bocca","Mulino"],
                "explanation":"Acqua dolce. Acqua potabile. Acqua minerale. Acqua in bocca. Acqua al proprio mulino."}]}
            """;
        var accepted=await Run(puzzle,puzzles,puzzles,",\"ratings\":[2,3,1]");
        Check(accepted.GetProperty("ratings").GetRawText()=="[3,1]" &&
            accepted.GetProperty("cards")[0].GetProperty("answer").GetString()=="Rosso" &&
            !provider.Inputs[^1].Input.Contains("\"difficulty\""),"Livelli associati alle singole carte dopo uno scarto");
        async Task ExpectPuzzleFailure(Task<JsonElement> request, GuillotineIssue expected)
        {
            try { await request; }
            catch(PlanFailure failure)
            {
                var trace=new PlanTrace {Model=model};
                trace.Begin("validate");
                var report=trace.Finish(failure);
                Check(report.Matches(model,false) && report.GuillotineIssue==expected &&
                    !report.Describe().Contains("riservato"),"Diagnostica Ghigliottina");
                return;
            }
            throw new InvalidOperationException("Revisione non valida accettata");
        }
        var fixedLevel=puzzle with {Editorial=puzzle.Editorial with {ReturnRatings=false}};
        await ExpectPuzzleFailure(Run(fixedLevel,puzzles,puzzles,",\"ratings\":[2,3,1]"),
            new("group",Easy:1,Hard:1,Invalid:1,InvalidRule:"guillotine"));
        await ExpectPuzzleFailure(Run(puzzle,puzzles,puzzles,",\"ratings\":[1,2]"),new("ratings"));
        foreach(var reason in new[]{"ambiguous","riservato"})
        {
            provider.Outputs.Enqueue(puzzles);
            provider.Outputs.Enqueue(JsonSerializer.Serialize(new {valid=false,reason}));
            await ExpectPuzzleFailure(CardDraft.GenerateAsync(plan,session,model,puzzle,json,ct),
                new(reason=="ambiguous"?"ambiguous":"review"));
        }

        var words = PlanJob.Local("words", "Attività") with
        {
            Words = new(2, []), Editorial = new([], ["frutto | dolce | Mela", "sport | ciclismo | Bicicletta"], Count: 2)
        };
        var validated = await Run(words, samples["words"], samples["words"], ",\"ratings\":[1,2]");
        Check(PlanCards.ParseDeck("words", validated.GetRawText()).Single().Answer == "Bicicletta",
            "Livelli per singola parola");

        var people = PlanJob.Local("people", "Teatro, difficoltà volto 2/5") with
        {
            People = new(1, [], ""), Editorial = new([], ["teatro | attrice | Stella Verde"], FaceDifficulty: 2)
        };
        var person = await Run(people, samples["people"], samples["people"]);
        Check(PersonSheet.ReadDelivery(person, people.People!).People.Single().Difficulty == 2 &&
            !provider.Inputs[^1].Input.Contains("2/5") &&
            !provider.Inputs[^1].Input.Contains("difficulty", StringComparison.OrdinalIgnoreCase),
            "Volti giudicati senza difficoltà in topic o nella bozza");
        var song = PlanJob.Local("songbook", "Pop") with
        {
            Difficulty = 3, Songbook = new("", []), Editorial = new([], ["Banda Blu | brano | Luna piena"])
        };
        var sheet = await Run(song, SongCandidate, SongCandidate);
        Check(sheet.GetProperty("difficulty").GetInt32() == 3 &&
            !provider.Inputs[^1].Input.Contains("difficulty", StringComparison.OrdinalIgnoreCase),
            "Canzone valutata senza difficoltà nella bozza");
        var sketch = PlanJob.Local("sketch", "Tema privato") with
        {
            Sketch = new("", [], true), Editorial = new([], ["frutto | albero | Mela"])
        };
        provider.Outputs.Enqueue(samples["sketch"]);
        provider.Outputs.Enqueue("""{"guess":"Mela","rating":2}""");
        var drawing = await CardDraft.GenerateAsync(plan, session, model, sketch, json, ct);
        Check(drawing.GetProperty("review").GetString()!.Contains("Mela"),
            "Disegno valutato senza indicare la soluzione");
        var hard=sketch with {Difficulty=3,Editorial=new([],[],Attempt:1){Direct=true}};
        foreach(bool blind in new[]{true,false})
        {
            var trace=new PlanTrace{Model=model};
            provider.Outputs.Enqueue(samples["sketch"]);
            provider.Outputs.Enqueue(blind ? """{"guess":"Mela","rating":1}""" :
                "{\"valid\":true,\"card\":"+samples["sketch"]+",\"ratings\":[1]}");
            try
            {
                await CardDraft.GenerateAsync(plan,session,model,hard with {Sketch=new("",[],blind)},json,ct,trace:trace);
                throw new Exception("Un disegno facile ha occupato un posto difficile");
            }
            catch(PlanFailure e) when(e.Reason=="rejected")
            {
                var report=trace.Finish(e);
                Check(report.Matches(model,false) && report.Counts?.Reasons.GetValueOrDefault("level")==1 &&
                    provider.Inputs[^2].Instructions.Contains("ultimo terzo"),"Livello errato distinto da formato errato");
            }
        }
        provider.Outputs.Enqueue(samples["sketch"]);
        provider.Outputs.Enqueue("""{"guess":"Incerto","rating":3}""");
        try
        {
            await CardDraft.GenerateAsync(plan,session,model,hard,json,ct);
            throw new Exception("Disegno illeggibile accettato come difficile");
        }
        catch(PlanFailure e) when(e.Reason=="rejected") { }
    }
}
