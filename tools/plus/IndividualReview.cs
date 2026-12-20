using System.Text.Json;
using MoscoGame.Cards;

namespace MoscoGame.Plus;

internal static partial class CardDraft
{
    private static string[] IndividualChecks(PlanJob job,JsonElement draft)
    {
        JsonElement[] items;
        try { items=Group(draft,job.Count).EnumerateArray().ToArray(); }
        catch(InvalidOperationException) { return ["Formato gruppo errato. Ricostruisci le carte con correct."]; }
        var issues=new List<string>();
        for(int i=0;i<job.Count;i++)
        {
            if(i>=items.Length) { issues.Add($"Carta {i+1} mancante."); continue; }
            try { ReadOne(job,items[i]); }
            catch(Exception e) when (e is InvalidOperationException or JsonException or ArgumentException or FormatException)
            {
                var detail=e is CardRuleException c ? c.Issue.Describe() :
                    e is WordValidationException w ? w.Issue.Describe() : "controlla i campi";
                issues.Add($"Carta {i+1} · {detail}");
            }
        }
        return issues.ToArray();
    }

    private static JsonElement ReadOne(PlanJob job,JsonElement item,int level=3)
    {
        if(item.ValueKind!=JsonValueKind.Object || item.TryGetProperty("cards",out _))
            throw new CardRuleException("fields");
        if(job.People!=null)
        {
            var person=item.Deserialize<PersonSheet>(JsonSerializerOptions.Web)??throw new JsonException();
            var single=JsonSerializer.SerializeToElement(new {people=new[]{person with {Difficulty=level}}},JsonSerializerOptions.Web);
            return JsonSerializer.SerializeToElement(PersonSheet.Read(single,job.People with {Count=1})[0],JsonSerializerOptions.Web);
        }
        return Reviewed(job,item);
    }

    // Never zip two potentially different-length arrays. An omitted or repeated
    // id cannot confirm its neighbour. Even an explicit keep must pass all rules.
    private static JsonElement ReadDecisions(PlanJob job,string candidate,JsonElement root,PlanTrace? trace)
    {
        if(root.ValueKind!=JsonValueKind.Object) throw new PlanFailure("format","Revisione illeggibile.");
        if(root.TryGetProperty("valid",out var valid) && valid.ValueKind!=JsonValueKind.True)
        {
            if(valid.ValueKind!=JsonValueKind.False) throw new PlanFailure("format","Decisione non valida.");
            throw Rejected();
        }
        if(!root.TryGetProperty("decisions",out var decisions) || decisions.ValueKind!=JsonValueKind.Array ||
            decisions.GetArrayLength()>job.Count)
            throw new PlanFailure("format","Mancano le decisioni per le singole carte.");

        JsonElement[] source=[];
        try
        {
            using var draft=JsonDocument.Parse(candidate,DraftOptions);
            source=Group(draft.RootElement,job.Count).EnumerateArray().Select(c=>c.Clone()).ToArray();
        }
        catch(Exception e) when(e is InvalidOperationException or JsonException or ArgumentException)
        { /* Only explicit corrections can be accepted without a readable draft. */ }

        var votes=new Dictionary<int,JsonElement>();
        foreach(var decision in decisions.EnumerateArray())
        {
            if(decision.ValueKind!=JsonValueKind.Object || !decision.TryGetProperty("id",out var id) ||
                id.ValueKind!=JsonValueKind.Number || !id.TryGetInt32(out int n) || n<1 || n>job.Count) continue;
            if(!votes.TryAdd(n,decision)) votes[n]=default;
        }
        var reasons=new Dictionary<string,int>();
        void Skip(string key) => reasons[key]=reasons.GetValueOrDefault(key)+1;
        var cards=new List<JsonElement>();
        var levels=new List<int>();
        var accepted=new HashSet<int>();
        int corrected=0;
        var seen=new HashSet<string>();
        int count=Math.Max(source.Length,votes.Keys.DefaultIfEmpty().Max());
        for(int n=1;n<=count;n++)
        {
            if(!votes.TryGetValue(n,out var vote) || vote.ValueKind!=JsonValueKind.Object ||
                !vote.TryGetProperty("action",out var action) || action.ValueKind!=JsonValueKind.String)
            { Skip("rating"); continue; }
            if(action.ValueEquals("reject"))
            {
                var reason=vote.TryGetProperty("reason",out var code) && code.ValueKind==JsonValueKind.String
                    ? code.GetString() : null;
                Skip(reason is "weak" or "ambiguous" or "theme" or "reveal" or "fact" or "invalid" or "duplicate"
                    ? reason : "review");
                continue;
            }
            if(!vote.TryGetProperty("rating",out var rating) || rating.ValueKind!=JsonValueKind.Number ||
                !rating.TryGetInt32(out int level) || level<1 || level>(job.People==null?3:5))
            { Skip("rating"); continue; }
            if(job.Editorial!.Targets==null && level!=(job.People==null?job.Difficulty:job.Editorial.FaceDifficulty)) { Skip("level"); continue; }
            var fix=action.ValueEquals("correct");
            JsonElement item;
            if(fix && vote.EnumerateObject().Count()==4 && vote.TryGetProperty("corrected",out var change)) item=change;
            else if(action.ValueEquals("keep") && vote.EnumerateObject().Count()==3 && n<=source.Length) item=source[n-1];
            else { Skip("invalid"); continue; }
            try
            {
                var clean=ReadOne(job,item,level);
                string key=job.Game switch {"quiz"=>"prompt","people"=>"name",_=>"answer"};
                if(!seen.Add(PersonSheet.Key(clean.GetProperty(key).GetString()!))) { Skip("duplicate"); continue; }
                accepted.Add(n);
                cards.Add(clean);
                levels.Add(level);
                if(fix) corrected++;
            }
            catch(Exception e) when(e is InvalidOperationException or JsonException or ArgumentException or FormatException or KeyNotFoundException)
            { Skip(e is CardRuleException { Issue.Rule:"reveal" } or WordValidationException { Issue.Rule:"reveal" } ? "reveal" : "invalid"); }
        }
        if(trace!=null && count>0) trace.Counts=new(count,corrected,reasons);
        if(cards.Count==0) throw Rejected();
        if(job.People!=null)
        {
            var skipped=Enumerable.Range(1,job.Count).Where(i=>!accepted.Contains(i)).Select(i=>new PersonIssue(i,"format"));
            return JsonSerializer.SerializeToElement(new {people=cards,skipped},JsonSerializerOptions.Web);
        }
        return JsonSerializer.SerializeToElement(new {cards,ratings=levels});
    }
}
