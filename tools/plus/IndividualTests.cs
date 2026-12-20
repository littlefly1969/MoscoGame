using System.Text.Json;
using MoscoGame.Cards;

namespace MoscoGame.Plus;

internal static partial class SelfTest
{
    private static async Task TestIndividualAsync(OpenAiPlan plan,OpenAiPlan.Session session,string model,
        SimulatedOpenAi provider,JsonSerializerOptions json,Dictionary<string,string> samples,CancellationToken ct)
    {
        async Task<(JsonElement Card,PlanReport Report)> Simulate(PlanJob job,object draft,object review)
        {
            provider.Outputs.Enqueue(JsonSerializer.Serialize(draft,json));
            provider.Outputs.Enqueue(JsonSerializer.Serialize(review,json));
            var trace=new PlanTrace{Model=model};
            var result=await CardDraft.GenerateAsync(plan,session,model,job,json,ct,trace:trace);
            var report=trace.Finish();
            Check(report.Matches(model,true),"Diagnostica valida");
            using var input=JsonDocument.Parse(provider.Inputs[^1].Input);
            foreach(var key in new[]{"difficulty","targets","faceDifficulty","attempt"})
                Check(!input.RootElement.TryGetProperty(key,out _),"Revisione senza obiettivi");
            return (result,report);
        }

        foreach(var game in samples.Keys.Where(g=>PlanCards.IsTextGame(g) || g=="people"))
        {
            var job=PlanJob.Local(game,"") with {
                People=game=="people"?new(1,[],""):null, Words=game=="words"?new(1,[]):null,
                Editorial=new([],[]){Direct=true,Targets=[1,0,0]} };
            using var sample=JsonDocument.Parse(samples[game]);
            var card=game switch { "words"=>sample.RootElement.GetProperty("cards")[0],
                "people"=>sample.RootElement.GetProperty("people")[0],_=>sample.RootElement };
            int rating=game=="people"?5:3;
            var (result,report)=await Simulate(job,new {cards=new[]{card}},
                new {decisions=new[]{new {id=1,action="keep",rating}}});
            Check(report.Counts?.Valid(1,1)==true && (game=="people"
                ? PersonSheet.ReadDelivery(result,job.People!).People.Single().Difficulty==5
                : result.GetProperty("ratings")[0].GetInt32()==rating),"Valutazione indipendente "+game);
            var review=provider.Inputs[^1].Instructions;
            var hard=job with {Editorial=job.Editorial! with {Targets=[0,0,1],Attempt=2}};
            await Simulate(hard,new {cards=new[]{card}},new {decisions=new[]{new {id=1,action="keep",rating}}});
            Check(provider.Inputs[^2].Instructions.Contains("due risposte plausibili") &&
                provider.Inputs[^1].Instructions==review && !review.Contains("due risposte plausibili"),
                "Cambio strategia riservato alla generazione "+game);
        }
        var batch=PlanJob.Local("guillotine","") with {Editorial=new([],[],Count:12){Direct=true,Targets=[5,5,2]}};
        var cards=Enumerable.Range(1,12).Select(i=>new{game="guillotine",answer="Risposta"+i,
            items=new[]{"Neve","Vino","Bandiera","Capelli","Foglio"},explanation="Proposta di prova."}).ToArray();
        var decisions=Enumerable.Range(1,12).Select(i=>(object)new {id=i,action="keep",rating=i%3+1}).ToArray();
        decisions[4]=new {id=5,action="keep"};
        decisions[6]=new {id=7,action="correct",rating=3,corrected=cards[6] with {answer="Bianco"}};
        var (group,metrics)=await Simulate(batch,new{cards},new {decisions=decisions.Reverse()});
        Check(group.GetProperty("cards").GetArrayLength()==11 && group.GetProperty("ratings")[4].GetInt32()==1 &&
            group.GetProperty("cards")[5].GetProperty("answer").GetString()=="Bianco" &&
            metrics.Counts is {Corrected:1,Proposed:12} counts && counts.Reasons["rating"]==1,
            "Un voto mancante non elimina le altre undici carte");
        decisions[0]=decisions[1];
        decisions[3]=new {id=4,action="reject",reason="testo riservato"};
        decisions[8]=new {id=9,action="correct",rating=1,corrected=new{answer="incompleta"}};
        var (_,failed)=await Simulate(batch,new{cards},new{decisions});
        Check(failed.Counts!.Valid(12,7) && failed.Counts.Reasons["review"]==1 &&
            !failed.Counts.Describe().Contains("riservato"),"ID ambigui e campi non affidabili");
        try
        {
            await Simulate(batch with {Editorial=batch.Editorial! with {Targets=null}},new{cards},
                new {decisions=new[]{new{id=1,action="keep",rating=3}}});
            throw new InvalidOperationException("Livello fisso ignorato");
        }
        catch(PlanFailure e) when(e.Reason=="rejected") { }
        Check(!new ReviewCounts(12,1,new(){{"riservato",1}}).Valid(12) &&
            !new ReviewCounts(12,1,new(){{"rating",12}}).Valid(12),"Conteggi non affidabili");
    }
}
