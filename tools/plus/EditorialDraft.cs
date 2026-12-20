using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using MoscoGame.Cards;

namespace MoscoGame.Plus;

internal static partial class CardDraft
{
    // Keep Italian text legible in the model's input even with a long memory.
    private static readonly JsonSerializerOptions ModelJson = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        MaxDepth = 16
    };
    private static readonly JsonDocumentOptions DraftOptions = new() { MaxDepth = 12, AllowDuplicateProperties = false };

    private static string Prompt(PlanJob job, bool review)
    {
        var prompt=job.Individual ? PlanCards.IndividualPrompt(job.Game,review)
            : job.Planning ? PlanCards.PlanningPrompt(job.Game,review)
            : PlanCards.EditorialPrompt(job.Game,job.Multiple,review);
        return review ? prompt : prompt+"\n"+PlanCards.WriterGuidance(job.Game,job.Difficulty,job.Editorial!);
    }

    // In particular, people requests can encode a second numeric level in the
    // topic ("..., difficoltà volto 3/5"). Do not leak it or explicit preferences.
    private static string WithoutLevel(string text) => string.Join(", ",
        Regex.Split(text, @"[,;\r\n]+").Where(part => !Regex.IsMatch(part,
            @"\b(diffic\w*|facil\w*|medi[ao]|livello|easy|hard|medium|rating|faceDifficulty)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)));

    private static void HideRatings(JsonNode? node)
    {
        if (node is JsonArray array)
            foreach (var child in array) HideRatings(child);
        if (node is not JsonObject obj) return;
        foreach (var (name, value) in obj.ToArray())
        {
            if (name.ToLowerInvariant() is "difficulty" or "facedifficulty" or "ratings" or "rating" or "review")
                obj.Remove(name);
            else HideRatings(value);
        }
    }

    private static string EditorialInput(PlanJob job, string? candidate)
    {
        var request = job.Editorial!;
        bool review = candidate != null;
        var input = JsonSerializer.SerializeToNode(new
        {
            job.Game, job.Audience, job.AdultsOnly, job.ExplicitContent,
            topic = review ? WithoutLevel(job.Topic) : job.Topic,
            instructions = review ? WithoutLevel(job.Instructions) : job.Instructions,
            request.Country, request.Memory, request.Topics, request.PlanCount,
            count = job.Count, decade = job.Songbook?.Decade,
            exclude = job.People?.Exclude ?? job.Sketch?.Exclude ?? job.Songbook?.Exclude ?? job.Words?.Exclude
        }, ModelJson)!.AsObject();
        if (!review)
        {
            input["attempt"]=request.Attempt;
            if (request.Targets!=null && job.Individual) input["targets"]=JsonSerializer.SerializeToNode(request.Targets);
            if (job.Game == "people") input["faceDifficulty"] = request.FaceDifficulty;
            else if ((!job.Individual || request.Targets==null) && (!job.Planning || job.Game!="guillotine"))
                input["difficulty"] = job.Difficulty;
        }
        else
        {
            string[] checks;
            try
            {
                using var draft = JsonDocument.Parse(candidate!, DraftOptions);
                checks = EditorialChecks(job, draft.RootElement);
                var clean = JsonNode.Parse(draft.RootElement.GetRawText());
                HideRatings(clean);
                input["draft"] = clean;
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
            {
                // A malformed draft could contain arbitrary instructions or the
                // requested rating. Allow reconstruction from the assigned topics.
                checks = job.Individual ? ["Bozza non leggibile. Ricostruisci le carte con correct."]
                    : ["Bozza non leggibile. Ricostruisci il contenuto richiesto."];
            }
            input["validation"] = JsonSerializer.SerializeToNode(checks, ModelJson);
        }
        return input.ToJsonString(ModelJson);
    }

    private static string[] EditorialChecks(PlanJob job, JsonElement draft)
    {
        if (job.Planning)
        {
            var valid = job.Editorial!.ReadPlan(draft, job.Game);
            return valid.Length == draft.GetProperty("topics").GetArrayLength()
                ? [] : ["Scarta ripetizioni, esclusioni e sintesi incomplete."];
        }
        if (job.Individual) return IndividualChecks(job,draft);
        if (!job.Multiple) return ReviewChecks(draft.GetRawText(), job, job.Words);
        var issues = new List<string>();
        var cards = Group(draft, job.Count);
        if (cards.GetArrayLength() != job.Count) issues.Add($"Il gruppo deve contenere {job.Count} carte.");
        int index = 0;
        foreach (var item in cards.EnumerateArray())
        {
            index++;
            foreach (var check in ReviewChecks(item.GetRawText(), job, null))
                issues.Add($"Carta {index} · {check}");
        }
        return issues.ToArray();
    }

    private static PlanFailure Rejected(QuizIssue? issue=null) =>
        new("rejected", "La revisione automatica ha respinto le proposte per il piano richiesto.") {QuizIssue=issue};

    private static PlanFailure RejectedGuillotine(GuillotineIssue issue) =>
        new("rejected", "La revisione automatica ha respinto la proposta.") {GuillotineIssue=issue};

    // Keep each blind rating attached to its original card, even when an
    // earlier card is malformed. Only mixed batches can use another level.
    private static JsonElement Guillotine(PlanJob job, JsonElement root, JsonElement card)
    {
        JsonElement[] items=job.Multiple ? Group(card,job.Count).EnumerateArray().ToArray() : [card];
        if(!root.TryGetProperty("ratings",out var ratings) || ratings.ValueKind!=JsonValueKind.Array ||
            ratings.GetArrayLength()!=items.Length) throw RejectedGuillotine(new("ratings"));
        var request=job.Editorial!;
        var cards=new List<JsonElement>();
        var levels=new List<int>();
        var answers=new HashSet<string>();
        int[] other=new int[3];
        int invalid=0,outside=0;
        string? rule=null;
        for(var i=0;i<items.Length;i++)
        {
            if(ratings[i].ValueKind!=JsonValueKind.Number || !ratings[i].TryGetInt32(out int level) || level is <1 or >3)
            {
                invalid++;
                rule??="ratings";
                continue;
            }
            try
            {
                var result=Reviewed(job,items[i]);
                var answer=result.GetProperty("answer").GetString()!;
                if(!request.Allows(job.Game,answer)) { outside++; continue; }
                if(!request.ReturnRatings && level!=job.Difficulty) { other[level-1]++; continue; }
                if(!answers.Add(PersonSheet.Key(answer))) { outside++; continue; }
                cards.Add(result);
                levels.Add(level);
            }
            catch(Exception e) when(e is InvalidOperationException or JsonException or ArgumentException)
            {
                invalid++;
                rule??=(e as CardRuleException)?.Issue.Rule ?? "json";
            }
        }
        if(cards.Count==0)
        {
            if(rule=="ratings") throw RejectedGuillotine(new("ratings"));
            throw RejectedGuillotine(new("group",other[0],other[1],other[2],invalid,outside,rule));
        }
        if(!job.Multiple) return cards[0];
        return request.ReturnRatings ? JsonSerializer.SerializeToElement(new { cards,ratings=levels })
            : JsonSerializer.SerializeToElement(new { cards });
    }

    private static (string,int) ReadGuess(string reply)
    {
        using var doc = JsonDocument.Parse(reply, DraftOptions);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("rating", out var rating) ||
            rating.ValueKind != JsonValueKind.Number || !rating.TryGetInt32(out int level) || level is <1 or >3 ||
            !root.TryGetProperty("guess", out var guess) || guess.ValueKind != JsonValueKind.String ||
            guess.GetString() is not { Length: > 0 and <= 100 } text || string.IsNullOrWhiteSpace(text) ||
            PersonSheet.Key(text)==PersonSheet.Key("Incerto"))
            throw Rejected();
        return (text,level);
    }

    private static void CheckSketchLevel(PlanJob job,int level,PlanTrace? trace)
    {
        if(job.Editorial!.Targets!=null || level==job.Difficulty) return;
        if(job.Editorial.Direct && trace!=null) trace.Counts=new(1,0,new(){{"level",1}});
        throw Rejected();
    }

    private static JsonElement Group(JsonElement card, int count)
    {
        if (card.ValueKind != JsonValueKind.Object || card.EnumerateObject().Count() != 1 ||
            !card.TryGetProperty("cards", out var items) || items.ValueKind != JsonValueKind.Array ||
            items.GetArrayLength() < 1 || items.GetArrayLength() > count)
            throw new CardRuleException("fields");
        return items;
    }

    // Ratings always align with the raw review, before any invalid item is
    // dropped. Reordering here could approve the wrong card after a rejection.
    private static bool[] Matches(JsonElement root, int count, int target, bool quiz=false)
    {
        if (!root.TryGetProperty("ratings", out var ratings) || ratings.ValueKind != JsonValueKind.Array ||
            ratings.GetArrayLength() != count) throw Rejected(quiz ? new QuizIssue("ratings") : null);
        var matches = ratings.EnumerateArray().Select(value => value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt32(out int rating) && rating == target).ToArray();
        if (quiz && !matches.Any(ok => ok) && ratings.EnumerateArray().Any(v =>
            v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int n) || n is < 1 or > 3))
            throw Rejected(new QuizIssue("ratings"));
        return matches;
    }

    private static JsonElement DeliverEditorial(PlanJob job, JsonElement root, JsonElement card,PlanTrace? trace)
    {
        var request = job.Editorial!;
        if (job.Planning)
        {
            var topics = request.ReadPlan(card, job.Game);
            if (topics.Length==0 && job.Game=="guillotine") throw RejectedGuillotine(new("plan"));
            if (topics.Length == 0) throw Rejected(job.Game=="quiz"?new QuizIssue("plan"):null);
            return JsonSerializer.SerializeToElement(new { topics });
        }
        if (job.Songbook != null)
        {
            // The reviewer assigned difficulty independently inside the sheet.
            var song = SongSheet.Read(card, job.Songbook, request.Targets!=null ? 0 : job.Difficulty);
            if (!request.Allows(job.Game, song.Title, song.Artist)) throw Rejected();
            return JsonSerializer.SerializeToElement(song, JsonSerializerOptions.Web);
        }
        if (job.People != null)
        {
            var group = PersonSheet.Inspect(card, job.People);
            if (group.People.Length == 0) throw new PersonValidationException(group.Skipped[0]);
            var accepted = new List<PersonSheet>();
            var skipped = group.Skipped.ToList();
            var seen = job.People.Exclude.Select(PersonSheet.Key).ToHashSet();
            int next = 0;
            for (var position = 1; position <= job.Count; position++)
            {
                if (group.Skipped.Any(s => s.Sheet == position)) continue;
                var person = group.People[next++];
                if (request.Targets==null && request.FaceDifficulty > 0 && person.Difficulty != request.FaceDifficulty)
                    skipped.Add(new(position, "level"));
                else if (!request.Allows(job.Game, person.Name) || !seen.Add(PersonSheet.Key(person.Name)))
                    skipped.Add(new(position, "subject"));
                else accepted.Add(person);
            }
            if (accepted.Count == 0) throw Rejected();
            return JsonSerializer.SerializeToElement(new { people = accepted, skipped }, JsonSerializerOptions.Web);
        }
        if (job.Words != null)
        {
            var batch = WordBatch.Inspect(card.GetRawText(), job.Words);
            int total = batch.Cards.Count + batch.Skipped.Count;
            if (total > job.Count) throw Rejected();
            var matches = Matches(root, total, job.Difficulty);
            var positions = Enumerable.Range(0, total).Where(i => !batch.Skipped.Any(s => s.Position == i + 1));
            var cards = batch.RequireCards().Zip(positions)
                .Where(pair => matches[pair.Second] && request.Allows(job.Game, pair.First.Answer))
                .Select(pair => new { game = "words", answer = pair.First.Answer, forbidden = pair.First.Forbidden })
                .ToArray();
            if (cards.Length == 0) throw Rejected();
            return JsonSerializer.SerializeToElement(new { game = "words", cards });
        }
        if(job.Game=="guillotine") return Guillotine(job,root,card);
        bool quiz=job.Game=="quiz";
        if (job.Sketch!=null)
        {
            if(!root.TryGetProperty("ratings",out var values) || values.ValueKind!=JsonValueKind.Array ||
                values.GetArrayLength()!=1 || values[0].ValueKind!=JsonValueKind.Number ||
                !values[0].TryGetInt32(out int rating) || rating is <1 or >3) throw Rejected();
            var drawing=Reviewed(job,card);
            if(!request.Allows(job.Game,drawing.GetProperty("answer").GetString()!)) throw Rejected();
            CheckSketchLevel(job,rating,trace);
            return request.Targets!=null ? JsonSerializer.SerializeToElement(new {card=drawing,rating}) : drawing;
        }
        if (!job.Multiple)
        {
            if (!Matches(root, 1, job.Difficulty,quiz)[0])
                throw Rejected(quiz ? new QuizIssue("group",Level:1) : null);
            var result = Reviewed(job, card);
            if (!request.Allows(job.Game, result.GetProperty("answer").GetString()!))
                throw Rejected(quiz ? new QuizIssue("group",Subject:1) : null);
            return result;
        }

        var items = Group(card, job.Count);
        var levels = Matches(root, items.GetArrayLength(), job.Difficulty,quiz);
        var valid = new List<JsonElement>();
        var answers = new HashSet<string>();
        int index=0,invalid=0,outside=0;
        foreach (var item in items.EnumerateArray())
        {
            if (!levels[index++]) continue;
            try
            {
                var result = Reviewed(job, item);
                var answer = result.GetProperty("answer").GetString()!;
                if (request.Allows(job.Game, answer) && answers.Add(PersonSheet.Key(answer))) valid.Add(result);
                else outside++;
            }
            catch (Exception ex) when (ex is InvalidOperationException or JsonException or ArgumentException)
            {
                invalid++;
            }
        }
        if (valid.Count == 0)
            throw Rejected(quiz ? new QuizIssue("group",levels.Count(v=>!v),invalid,outside) : null);
        return JsonSerializer.SerializeToElement(new { cards = valid });
    }
}
