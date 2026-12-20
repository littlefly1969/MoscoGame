using System.Text.Json;
using MoscoGame.Cards;
using MoscoGame.Core;

namespace MoscoGame.Plus;

internal sealed record PlanChoice(string Id, string Title, string Artist);

internal sealed record PlanJob(string Id, string Game, string Topic, int Difficulty, string Audience,
    bool AdultsOnly, bool ExplicitContent, string Instructions, PlanChoice[] Choices, PeopleRequest? People = null, SketchRequest? Sketch = null,
    SongRequest? Songbook = null, string Model = "", WordRequest? Words = null, EditorialRequest? Editorial = null)
{
    internal static PlanJob Local(string game, string topic) =>
        new(Guid.NewGuid().ToString("N"), game, topic, 2, "Famiglie", false, false, PlanCards.DefaultInstructions(game), []);

    internal string RequestedModel => People?.Model ?? Sketch?.Model ?? Songbook?.Model ?? Model;

    internal bool Planning => Editorial is { PlanCount: > 0 };
    internal bool Individual => Editorial?.Direct==true && (PlanCards.IsTextGame(Game) || Game=="people");
    internal bool Multiple => Editorial is { Count: > 1 } && Game != "words" && PlanCards.IsTextGame(Game);
    internal int Count => People?.Count ?? Words?.Count ?? Editorial?.Count ?? 1;

    internal void Validate()
    {
        static bool Text(string? text, int limit) =>
            !string.IsNullOrWhiteSpace(text) && text.Length <= limit && !text.Any(char.IsControl);

        static bool Metadata(string s) => !s.Contains("://") &&
            !s.Contains("data:", StringComparison.OrdinalIgnoreCase) && !s.Contains('<') && !s.Contains('>');

        People?.Validate();
        Sketch?.Validate();
        Songbook?.Validate();
        Words?.Validate();
        Editorial?.Validate(Game);
        if (Editorial is {} request && !Planning &&
            (request.Topics.Length > 0 && request.Topics.Length != Count ||
             request.Count > 1 && request.Count != Count || Game == "words" && Words == null))
            throw new InvalidOperationException("Quantità del piano editoriale non valida.");
        if (Words != null && Game != "words") throw new InvalidOperationException("Lotto di parole non valido.");
        if ((Game=="songbook")!=(Songbook!=null)) throw new InvalidOperationException("Richiesta canzone non valida.");
        if ((Game=="sketch")!=(Sketch!=null)) throw new InvalidOperationException("Richiesta disegno non valida.");
        if ((Game=="people")!=(People!=null)) throw new InvalidOperationException("Lotto non valido.");
        if (Model is not {Length: <=100} || Model.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.') ||
            Model.Length>0 && (People!=null || Sketch!=null || Songbook!=null))
            throw new InvalidOperationException("Modello del lotto non valido.");
        if (!Guid.TryParseExact(Id, "N", out _) ||
            (!PlanCards.IsTextGame(Game) && Game is not ("echoSong" or "people" or "sketch" or "songbook")) ||
            Topic is not { Length: <= 300 } || Topic.Any(char.IsControl) ||
            Difficulty is < 1 or > 3 || !Text(Audience, 100) || (ExplicitContent && !AdultsOnly) ||
            Instructions is not { Length: <= 1200 } ||
            Instructions.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')) ||
            Choices is null || (Game=="echoSong" ? Choices.Length>100 : Choices.Length != 0) ||
            Choices.Any(c => c is null || !Text(c.Id, 128) || !Text(c.Title, 100) || !Text(c.Artist, 100)) ||
            (Game == "echoSong" && Choices.Any(c => !Metadata(c.Title) || !Metadata(c.Artist) ||
                c.Id.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not '-' and not '_'))) ||
            Choices.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != Choices.Length)
            throw new InvalidOperationException("Parametri della prova non validi.");
    }
}

internal static partial class CardDraft
{
    private static string[] ReviewChecks(string draft, PeopleRequest request)
    {
        try
        {
            using var doc = JsonDocument.Parse(draft, new JsonDocumentOptions { MaxDepth=12, AllowDuplicateProperties=false });
            return PersonSheet.Inspect(doc.RootElement,request).Skipped.Select(x=>x.Describe()).ToArray();
        }
        catch (PersonValidationException error) { return [error.Issue.Describe()]; }
        catch (JsonException) { return ["Bozza JSON illeggibile. Ricostruisci il gruppo completo."]; }
    }

    private static string[] ReviewChecks(string draft, WordRequest request)
    {
        try
        {
            var batch = WordBatch.Inspect(draft, request);
            var checks = batch.Skipped.Select(issue => issue.Describe()).ToList();
            if (batch.Cards.Count + batch.Skipped.Count != request.Count)
                checks.Add($"Il gruppo deve contenere {request.Count} carte.");
            return checks.ToArray();
        }
        catch (WordValidationException error) { return [error.Issue.Describe()]; }
    }

    private static List<Card> Parse(PlanJob job, string raw) =>
        PlanCards.ParseGenerated(job.Game, raw);

    private static string[] ReviewChecks(string draft, PlanJob job, WordRequest? words)
    {
        if (job.People != null) return ReviewChecks(draft, job.People);
        if (words != null) return ReviewChecks(draft, words);
        try
        {
            if (job.Songbook != null)
            {
                using var doc = JsonDocument.Parse(draft, new JsonDocumentOptions { MaxDepth=12, AllowDuplicateProperties=false });
                SongSheet.Read(doc.RootElement, job.Songbook, job.Difficulty);
            }
            else Parse(job, draft);
            return [];
        }
        catch (SketchValidationException ex) { return [ex.Issue.Describe()]; }
        catch (CardRuleException ex) { return [ex.Issue.Describe()]; }
        catch (JsonException) { return [new CardIssue("json").Describe()]; }
    }

    // Only return a reviewed payload. Preserve the wire format, including the
    // absence of optional fields, when removing equivalent aliases.
    private static JsonElement Reviewed(PlanJob job, JsonElement card)
    {
        var parsed = Parse(job, card.GetRawText());
        if (parsed.Count == 1 && card.TryGetProperty("variants", out var aliases) &&
            aliases.GetArrayLength() != parsed[0].Variants.Count)
        {
            var clean = System.Text.Json.Nodes.JsonNode.Parse(card.GetRawText())!.AsObject();
            clean["variants"] = JsonSerializer.SerializeToNode(parsed[0].Variants);
            return JsonSerializer.SerializeToElement(clean);
        }
        return card.Clone();
    }

    internal static async Task<JsonElement> GenerateAsync(OpenAiPlan openAi, OpenAiPlan.Session session, string model,
        PlanJob job, JsonSerializerOptions json, CancellationToken ct, Func<Task>? beforeReview = null, PlanTrace? trace = null)
    {
        job.Validate();
        if (job.RequestedModel.Length>0 && job.RequestedModel!=model)
            throw new InvalidOperationException("Il modello richiesto non è attivo sul connettore.");
        // Keep account and job identifiers local. Never splice organiser text into developer instructions.
        var words = job.Game == "words" ? job.Words ?? new WordRequest(WordRequest.GroupSize, []) : null;
        object Input(string? draft) => new
        {
            job.Game, job.Topic, job.Difficulty, job.Audience, job.AdultsOnly, job.ExplicitContent,
            job.Instructions, job.Choices, count=job.People?.Count ?? words?.Count,
            exclude=job.People?.Exclude ?? job.Sketch?.Exclude ?? job.Songbook?.Exclude ?? words?.Exclude, draft
        };
        var textLimit = PlanCards.MaxOutputChars(job.People, job.Editorial);
        trace?.Begin("generate");
        var candidate = await openAi.CompleteAsync(session, model,
            job.Editorial == null ? PlanCards.GenerationPrompt(job.Game) : Prompt(job, false),
            job.Editorial == null ? JsonSerializer.Serialize(Input(null), json) : EditorialInput(job, null),
            ct, textLimit,trace:trace);

        // A malformed draft can still be repaired. Only the complete second response can leave the connector.
        ct.ThrowIfCancellationRequested();
        trace?.Begin("delivery");
        if (beforeReview != null) await beforeReview();
        if (!job.Planning && job.Sketch?.BlindReview==true)
        {
            // The recognition request is independent. No answer, metadata, prompt or previous response.
            trace?.Begin("validate");
            var sketch=Parse(job,candidate).Single();
            if (job.Editorial?.Allows(job.Game, sketch.Answer) == false) throw Rejected();
            trace?.Begin("review");
            var guess=await openAi.CompleteAsync(session,model,
                job.Editorial == null ?
                    "Indovina il soggetto del disegno. Rispondi solo con un nome o una breve frase in italiano entro 100 caratteri. Se non è chiaro scrivi Incerto."
                    : PlanCards.BlindSketchPrompt,
                job.Editorial == null ? "Cosa vedi?" : JsonSerializer.Serialize(new { job.Audience }, json),
                ct,512,SketchRequest.Render(sketch.Ink!,progressive:job.Editorial!=null),trace);
            trace?.Begin("validate");
            int rating=job.Difficulty;
            bool mixed=job.Editorial?.Targets!=null;
            if (job.Editorial != null)
            {
                (guess,rating)=ReadGuess(guess);
                CheckSketchLevel(job,rating,trace);
            }
            var checkedCard=JsonSerializer.SerializeToElement(new {game="sketch",answer=sketch.Answer,
                variants=sketch.Variants,ink=sketch.Ink,review="Riconoscimento senza soluzione · "+guess.Trim()});
            PlanCards.Parse("sketch",checkedCard.GetRawText());
            return mixed ? JsonSerializer.SerializeToElement(new {card=checkedCard,rating}) : checkedCard;
        }
        trace?.Begin("review");
        string ReviewInput()
        {
            if (job.Editorial != null) return EditorialInput(job, candidate);
            var input = JsonSerializer.SerializeToNode(Input(candidate),json)!.AsObject();
            input["validation"] = JsonSerializer.SerializeToNode(ReviewChecks(candidate, job, words), json);
            return input.ToJsonString(json);
        }
        var review = await openAi.CompleteAsync(session, model,
            job.Editorial == null ? PlanCards.ReviewPrompt(job.Game) : Prompt(job, true),
            ReviewInput(), ct, textLimit,trace:trace);
        trace?.Begin("validate");
        using var result = JsonDocument.Parse(review, new JsonDocumentOptions { MaxDepth = 12, AllowDuplicateProperties = false });
        var root = result.RootElement;
        if (job.Individual)
            return ReadDecisions(job,candidate,root,trace);
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("valid", out var decision) &&
            decision.ValueKind == JsonValueKind.False)
        {
            if(job.Game=="guillotine")
            {
                var reason=root.TryGetProperty("reason",out var code) && code.ValueKind==JsonValueKind.String
                    ? code.GetString() : null;
                throw RejectedGuillotine(GuillotineIssue.Review(reason,job.Planning));
            }
            throw new PlanFailure("rejected", "La revisione automatica ha respinto la carta.")
                {QuizIssue=job.Game=="quiz" ? new QuizIssue(job.Planning?"planRejected":"review") : null};
        }
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("valid", out var accepted) ||
            accepted.ValueKind != JsonValueKind.True)
            throw new PlanFailure("format", "La revisione automatica non contiene una decisione valida.");
        if (job.Editorial == null && job.Sketch!=null && root.TryGetProperty("unchanged",out var unchanged))
        {
            if (unchanged.ValueKind!=JsonValueKind.True || root.EnumerateObject().Count()!=2)
                throw new PlanFailure("format","Conferma del disegno ambigua.");
            // The reviewer cannot override the local checks, even by confirming an invalid draft.
            return Reviewed(job, JsonSerializer.Deserialize<JsonElement>(candidate));
        }
        if (!root.TryGetProperty("card", out var card) ||
            card.ValueKind != JsonValueKind.Object || card.GetRawText().Length > textLimit)
            throw new PlanFailure("format", "La revisione automatica ha respinto la carta o non ha restituito una carta completa.");

        if (job.Editorial != null) return DeliverEditorial(job, root, card, trace);
        if (job.People!=null)
        {
            // Forward only validated fields, independent of extra payload or whitespace.
            var group = PersonSheet.Inspect(card, job.People);
            if (group.People.Length==0) throw new PersonValidationException(group.Skipped[0]);
            return JsonSerializer.SerializeToElement(group, JsonSerializerOptions.Web);
        }
        if (job.Songbook!=null)
        {
            var song = SongSheet.Read(card,job.Songbook,job.Difficulty);
            return JsonSerializer.SerializeToElement(song, JsonSerializerOptions.Web);
        }
        if (job.Words != null)
        {
            // Discard invalid members only after a positive review. Never fall back to the draft.
            var acceptedWords = WordBatch.Inspect(card.GetRawText(), job.Words).RequireCards();
            return JsonSerializer.SerializeToElement(new
            {
                game = "words",
                cards = acceptedWords.Take(job.Words.Count).Select(c => new { game = "words", answer = c.Answer, forbidden = c.Forbidden })
            });
        }
        return Reviewed(job, card);
    }
}
