using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MoscoGame.Cards;
using MoscoGame.Core;
using Microsoft.AspNetCore.WebUtilities;

namespace MoscoGame.Plus;

internal static partial class SelfTest
{
    private static async Task TestPeopleStreamAsync(PersonalPlans api, string binding,
        SimulatedOpenAi provider, CancellationToken ct)
    {
        static string[] Items(int count, int length, char fill = 'a') =>
            Enumerable.Range(1,count).Select(i => i.ToString().PadRight(length,fill)).ToArray();
        var before = provider.Responses;
        int filled = 0;
        foreach (var count in new[] { 4, 4, 2 })
        {
            var request = new PeopleRequest(count, [], "");
            var job = PlanJob.Local("people","Teatro") with { People = request };
            var people = Enumerable.Range(filled, count).Select(i =>
                new PersonSheet($"Interprete {i}", Items(8,80), "Teatro", "Italia", "Oggi", 3, "Attore",
                    1970, new string('è',600), Items(5,160), Items(4,240), Items(5,240,'ò'))).ToArray();
            var card = JsonSerializer.Serialize(new { people }, JsonSerializerOptions.Web);
            Check(card.Length > PlanCards.MaxCardChars, "Schede oltre il limite di una carta");
            // Split the text into small deltas, as in a real stream with per-token metadata.
            var stream = new StringBuilder();
            for (int i=0; i<card.Length; i+=4)
            {
                var delta = card.Substring(i,Math.Min(4,card.Length-i));
                stream.Append("event: response.output_text.delta\ndata: ")
                    .Append(JsonSerializer.Serialize(new { type="response.output_text.delta", delta,
                        sequence_number=i/4, output_index=0, content_index=0 })).Append("\n\n");
            }
            stream.Append("data: {\"type\":\"response.completed\"}\n\n");
            Check(stream.Length > 256*1024,"Metadati oltre il vecchio limite");
            provider.NextReply = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                { Content = new StringContent(stream.ToString(),Encoding.UTF8,"text/event-stream") };
            provider.Outputs.Enqueue("{\"valid\":true,\"card\":"+card+"}");
            var result = await api.Generate(binding,job,ct);
            using var reviewInput = JsonDocument.Parse(provider.Inputs[^1].Input);
            var sheets = PersonSheet.Read(result.Card,request);
            Check(reviewInput.RootElement.GetProperty("draft").GetString()==card &&
                result.Report.Matches(result.Model,true) && sheets[^1].Biography==people[^1].Biography &&
                sheets[^1].Clues[^1]==people[^1].Clues[^1],"Bozza, revisione e consegna senza tagli");
            filled += sheets.Length;
        }
        Check(filled==10 && provider.Responses==before+6 && provider.Outputs.Count==0,
            "Dieci personaggi in tre gruppi senza chiamate extra");
    }

    private static async Task TestSketchChecks(PersonalPlans api,string binding,SimulatedOpenAi provider,CancellationToken ct)
    {
        const string good="""
            {"game":"sketch","answer":"Lampada","variants":["Lume"],"review":"Contorni chiari.",
             "ink":[[0,6,400,200,130,80,0],[0,6,400,280,400,380],[1,8,300,380,500,380],[0,6,400,120,400,90]]}
            """;
        const string confirmed="""{"valid":true,"unchanged":true}""";
        var bad=good.Replace("500,380","500,580");
        var job=PlanJob.Local("sketch","Oggetti quotidiani") with { Sketch=new SketchRequest("",[],false) };
        var before=provider.Responses;
        provider.Outputs.Enqueue(bad);
        provider.Outputs.Enqueue("{\"valid\":true,\"card\":"+good+"}");
        var fixedCard=await api.Generate(binding,job,ct);
        using var request=JsonDocument.Parse(provider.Inputs[^1].Input);
        var hint=request.RootElement.GetProperty("validation")[0].GetString()!;
        Check(hint.Contains("tratto 3") && hint.Contains("480") && !hint.Contains("Lampada") &&
            fixedCard.Card.GetProperty("ink")[2][5].GetInt32()==380,"Correzione mirata di un tratto fuori foglio");
        provider.Outputs.Enqueue(good);
        provider.Outputs.Enqueue(confirmed);
        Check((await api.Generate(binding,job,ct)).Card.GetProperty("answer").GetString()=="Lampada",
            "Conferma esplicita di un disegno valido");
        foreach(var blind in new[]{false,true})
        {
            provider.Outputs.Enqueue(bad);
            if(!blind) provider.Outputs.Enqueue(confirmed);
            try
            {
                await api.Generate(binding,job with {Sketch=new SketchRequest("",[],blind)},ct);
                throw new Exception("Disegno fuori foglio accettato");
            }
            catch(PlanError error) when(error.Report is {} report)
            {
                Check(report.Matches(fixedCard.Model,false) && report.DrawingIssue==new SketchIssue("bounds",3) &&
                    !error.Message.Contains("Lampada") && error.Message.Contains("tratto 3") &&
                    !(report with {DrawingIssue=new("private",3)}).Matches(fixedCard.Model,false) &&
                    !(report with {DrawingIssue=new("bounds",65)}).Matches(fixedCard.Model,false),
                    "Diagnosi circoscritta al tratto anche in verifica visiva");
            }
        }
        Check(provider.Responses==before+7,"Nessuna chiamata extra per i disegni");
        foreach(var (input,rule) in new[]{
            (good.Replace("Lume","Làmpada"),"variants"),(good.Replace("130,80","130,240"),"ellipse"),
            (good.Replace("0,6","0,1"),"width"),(good.Replace("1,8","7,8"),"color"),
            (good.Replace("1,8","1,8.5"),"shape"),(good.Replace("Contorni chiari.",new string('x',181)),"review")})
        {
            try { PlanCards.Parse("sketch",input); throw new Exception("Errore ignorato nel disegno"); }
            catch(SketchValidationException e) when(e.Issue.Rule==rule) { }
        }
    }

    private static async Task TestPersonChecks(PersonalPlans api, string binding,
        SimulatedOpenAi provider, CancellationToken ct)
    {
        var request=new PeopleRequest(2,[],"");
        var job=PlanJob.Local("people","Sport") with { People=request };
        var first=new PersonSheet("Marco Rossi",["Rossi"],"Sport","Italia","Oggi",2,"Atleta",
            1970,"Biografia",[],["Un primato"],["Nel prossimo turno","Due","Tre","Quattro","Cinque"]);
        first.Validate(); // "prossimo" contains "rossi" but never reveals the answer.
        var second=first with { Name="Stella Verde", Aliases=["Verde"] };
        var bad=second with { Clues=["Uno","Due","La parola VÉRDE!","Quattro","Cinque"] };
        string Batch(params PersonSheet[] people) => JsonSerializer.Serialize(new { people },JsonSerializerOptions.Web);
        void Pair(string draft,string review)
        {
            provider.Outputs.Enqueue(draft);
            provider.Outputs.Enqueue("{\"valid\":true,\"card\":"+review+"}");
        }
        var before=provider.Responses;
        Pair(Batch(first,bad),Batch(first,second));
        var fixedResult=await api.Generate(binding,job,ct);
        using var review=JsonDocument.Parse(provider.Inputs[^1].Input);
        var hints=review.RootElement.GetProperty("validation");
        Check(hints.GetArrayLength()==1 && hints[0].GetString()!.Contains("Scheda 2") &&
            hints[0].GetString()!.Contains("indizio 3") && !hints[0].GetString()!.Contains("Verde") &&
            PersonSheet.ReadDelivery(fixedResult.Card,request).People.Length==2,"Correzione mirata del secondo personaggio");

        Pair("bozza incompleta",Batch(first,bad));
        var partialResult=await api.Generate(binding,job,ct);
        var partial=PersonSheet.ReadDelivery(partialResult.Card,request);
        Check(partial.People.Single().Name==first.Name && partial.Skipped.Single()==new PersonIssue(2,"reveal",3) &&
            !partialResult.Card.GetRawText().Contains("Verde"),"Consegna solo le schede valide");

        Pair(Batch(first),Batch(first with { Facts=[] },bad));
        try { await api.Generate(binding,job,ct); throw new InvalidOperationException("Schede errate accettate"); }
        catch (PlanError error) when (error.Report is {} report)
        {
            Check(report.Matches(fixedResult.Model,false) && report.Issue==new PersonIssue(1,"facts") &&
                error.Message.Contains("curiosità") && !error.Message.Contains(first.Name) &&
                !(report with {Issue=new PersonIssue(2,"private")}).Matches(fixedResult.Model,false),
                "Diagnosi circoscritta a posizione e regola");
        }
        Check(provider.Responses==before+6,"Nessun tentativo aggiuntivo per i personaggi");
        using var missing=JsonDocument.Parse(Batch(first));
        try { PersonSheet.ReadDelivery(missing.RootElement,request); throw new Exception("Gruppo incompleto accettato"); }
        catch (PersonValidationException e) when (e.Issue.Rule=="count") { }
        using var forged=JsonDocument.Parse("""{"people":[],"skipped":[{"sheet":9,"rule":"private"}]}""");
        try { PersonSheet.ReadDelivery(forged.RootElement,request); throw new Exception("Scarto non verificato"); }
        catch (PersonValidationException e) when (e.Issue.Rule=="count") { }
    }

    private static async Task TestServerAsync(OpenAiPlan plan,SimulatedOpenAi provider,string root,CancellationToken ct)
    {
        var data=Directory.CreateDirectory(Path.Combine(root,"vault")).FullName;
        var keys=Directory.CreateDirectory(Path.Combine(root,"keys")).FullName;
        var first=new string('a',64);
        var second=new string('b',64);
        var job=PlanJob.Local("quiz","Conti");
        string host;
        static async Task ExpectError(Func<Task> work,int status)
        {
            try { await work(); }
            catch (PlanError error) when (error.Status==status) { return; }
            throw new InvalidOperationException("Il servizio ha accettato un collegamento non valido.");
        }
        void PrepareCard()
        {
            provider.Outputs.Enqueue(Candidate);
            provider.Outputs.Enqueue("{\"valid\":true,\"card\":"+Candidate+"}");
        }

        using (var vault=new PlanVault(data,keys))
        {
            host=vault.HostId;
            var api=new PersonalPlans(vault,plan);
            async Task<PersonalPlans.Completion> Complete(string value,bool retry=false)
            {
                var (url,name)=api.Begin(value,7070);
                var query=QueryHelpers.ParseQuery(new Uri(url).Query);
                Check(name=="Ada" && query["ext_agent_host_id"]==host,"Host persistente e proprietario");
                Check(query["client_id"]==(retry?ClientId:"dynamic_agent_client"),"Registrazione invariata");
                provider.SetAuthorization(query["redirect_uri"].ToString(),query["nonce"].ToString(),
                    query["code_challenge"].ToString());
                var code="simulated-code-"+(provider.ExchangeAttempts+1);
                return await api.Finish(value,query["state"].ToString(),code,ClientId,ct);
            }
            async Task Failed(string value,string label,bool retry=false)
            {
                try { await Complete(value,retry); }
                catch (PlanError error) when (error.Status==503 && error.Message==label)
                {
                    Check(!api.GetStatus(first).Online && vault.Find(first)==null,"Nessun profilo parziale");
                    await ExpectError(()=>Task.FromResult(api.Begin(value,7070)),401);
                    return;
                }
                throw new InvalidOperationException("Diagnosi mancante "+label);
            }

            var unused=api.Issue(first,"Ada");
            var ticket=api.Issue(first,"Ada");
            await ExpectError(()=>Task.FromResult(api.Begin(unused,7070)),401);
            var revoked=provider.Revocations;
            provider.AllowPlan=false;
            await Failed(ticket,"CHAT_PERMISSIONS_FAILED");
            provider.AllowPlan=true;
            provider.CatalogPadding=4*1024*1024;
            await Failed(api.Issue(first,"Ada"),"CHAT_MODELS_SIZE");
            Check(provider.Revocations==revoked+2,"Revoca delle due sessioni non salvate");
            provider.ExpectedRevocation="rotated";
            provider.CatalogPadding=320*1024;
            provider.RejectGrant=true;
            var denied=await Complete(api.Issue(first,"Ada"));
            Check(!denied.Linked && denied.RetryTicket!=null,"Nuova autorizzazione richiesta");
            await Failed(denied.RetryTicket!,"CHAT_TOKEN_GRANT",true);
            ticket=api.Issue(first,"Ada");
            var retry=await Complete(ticket);
            Check(!retry.Linked && retry.RetryTicket!=null && retry.RetryTicket!=ticket,"Nuovo codice monouso");
            await ExpectError(()=>api.Finish(ticket,"state","code",ClientId,ct),401);
            provider.RejectGrant=false;
            var completed=await Complete(retry.RetryTicket!,true);
            Check(completed.Linked && completed.Model=="gpt-6.10-pro" && api.GetStatus(first).Online,
                "Modello e identità del profilo server con catalogo esteso");
            await ExpectError(()=>api.Finish(retry.RetryTicket!,"state","code",ClientId,ct),401);
            provider.CatalogPadding=0;
            await ExpectError(()=>api.Generate(second,job,ct),503);
            var one=vault.Find(first)!;
            await ExpectError(()=>Task.Run(()=>vault.Update(second,one with {
                Session=one.Session with { Client="other_client" } })),409);
            await ExpectError(()=>Task.Run(()=>vault.Update(second,one with { Subject="other_subject" })),409);
            vault.Update(second,one with { Subject="other_subject",
                Session=one.Session with { Client="other_client",Access="second-owner-access",Refresh="second-refresh" } });
            vault.Update(first,one with { Session=one.Session with { Expires=DateTimeOffset.UtcNow } });
            var file=Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(data,"accounts.bin")));
            Check(!file.Contains(Refresh) && !file.Contains("second-owner-access") &&
                !file.Contains("simulated-subject"),"Cifratura archivio");
        }

        using (var vault=new PlanVault(data,keys))
        {
            var api=new PersonalPlans(vault,plan);
            Check(vault.HostId==host && api.GetStatus(second).Online,"Ripristino dei due account");
            provider.ExpectedBearer="second-owner-access";
            PrepareCard();
            var generated=await api.Generate(second,job,ct);
            Check(generated.Card.GetProperty("answer").GetString()=="cinque","Solo il token del secondo organizzatore");
            Check(generated.Report.Matches(generated.Model,true), "Tempi di generazione e revisione");
            var beforeTest=provider.Responses;
            Check((await api.Catalog(second,ct)).Single(m=>m.Slug==generated.Model).Efforts.SequenceEqual(["high"]),
                "Livelli di ragionamento comunicati dal catalogo");
            Check((await api.Models(second,ct)).Contains(generated.Model) && provider.Responses==beforeTest,
                "Controllo modelli senza inferenza");
            async Task CheckFailure(string stage,string reason,string? code=null,int? status=null)
            {
                try { await api.Generate(second,job,ct); }
                catch (PlanError ex) when (ex.Status==503 && ex.Report is {} report)
                {
                    Check(report.Stage==stage && report.Reason==reason && report.ProviderCode==code &&
                        report.Matches(generated.Model,false) && ex.Message==report.Describe() &&
                        (status==null || (report.HttpStatus==status && ex.Message.Contains($"HTTP {status}"))) &&
                        !ex.Message.Contains("private") && !ex.Message.Contains("cinque"),"Diagnosi "+stage+" "+reason);
                    return;
                }
                throw new InvalidOperationException("Errore di generazione non classificato");
            }
            provider.NextReply=new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.BadRequest)
            {
                Content=new StringContent("""{"error":{"code":"unsupported_model","message":"private"}}""")
            };
            await CheckFailure("generate","http","unsupported_model");
            provider.NextReply=new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.Forbidden)
            {
                Content=new StringContent("""{"error":{"code":"private"}}""")
            };
            await CheckFailure("generate","access");
            Check(api.GetStatus(second).Online,"Un rifiuto di accesso non cancella la sessione");
            provider.NextReply=new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content=new StringContent("data: {\"type\":\"response.failed\",\"response\":{\"error\":{\"code\":\"rate_limit_exceeded\"}}}\n\n",
                    Encoding.UTF8,"text/event-stream")
            };
            await CheckFailure("generate","quota","rate_limit_exceeded",200);

            void Reply(string body,string? type)
            {
                var content=new StringContent(body,Encoding.UTF8,type ?? "text/plain");
                if (type==null) content.Headers.ContentType=null;
                provider.NextReply=new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content=content };
            }
            var delta="data: "+System.Text.Json.JsonSerializer.Serialize(new { type="response.output_text.delta",
                delta=Candidate })+"\r\n\r\n";
            var done="data: {\"type\":\"response.completed\"}\r\n\r\n";
            foreach (var type in new string?[] { null,"application/json","application/octet-stream","text/plain" })
            {
                var count=provider.Responses;
                Reply(": keep-alive\r\nevent: response.output_text.delta\r\n"+delta+done,type);
                provider.Outputs.Enqueue("{\"valid\":true,\"card\":"+Candidate+"}");
                var accepted=await api.Generate(second,job,ct);
                Check(accepted.Card.GetProperty("answer").GetString()=="cinque" && provider.Responses==count+2 &&
                    accepted.Report.Matches(generated.Model,true),"Eventi completi con intestazione assente o errata");
            }
            var attempts=provider.Responses;
            Reply(" \n<html>private</html>","text/html");
            await CheckFailure("generate","stream_html",status:200);
            Reply("",null);
            await CheckFailure("generate","stream_empty",status:200);
            Reply("private","text/plain");
            await CheckFailure("generate","stream",status:200);
            Reply(Candidate,"application/json");
            await CheckFailure("generate","stream_json",status:200);
            Reply("{\n\"error\":{\"code\":\"unsupported_model\",\"message\":\"private\"}\n}","application/json");
            await CheckFailure("generate","stream_error","unsupported_model",200);
            Reply("""{"error":{"code":"private"}}""","text/event-stream");
            await CheckFailure("generate","stream_error",status:200);
            Reply(delta+"data: [DONE]\n\n","text/plain");
            await CheckFailure("generate","incomplete",status:200);
            Reply(delta+"data: {\"type\":\"response.failed\",\"response\":{\"error\":{\"code\":\"rate_limit_exceeded\"}}}\n\n"+done,null);
            await CheckFailure("generate","quota","rate_limit_exceeded",200);
            Reply(new string('x',262145),"text/plain");
            await CheckFailure("generate","event_size");
            Check(provider.Responses==attempts+9 && provider.Outputs.Count==0,"Nessun nuovo tentativo o revisione dopo un errore");
            Reply("data: "+new string('x',140000)+"\ndata: "+new string('y',140000)+"\n\n","text/event-stream");
            await CheckFailure("generate","event_size");
            Reply(string.Concat(Enumerable.Repeat(":"+new string('x',4095)+"\n",1024)),"text/event-stream");
            await CheckFailure("generate","stream_size");
            provider.Outputs.Enqueue(new string('x',PlanCards.MaxCardChars+1));
            await CheckFailure("generate","text_size");
            provider.Outputs.Enqueue(Candidate);
            provider.Outputs.Enqueue(new string('x',PlanCards.MaxCardChars+1));
            await CheckFailure("review","text_size");
            await CheckFailure("generate","incomplete");
            provider.Outputs.Enqueue(Candidate);
            await CheckFailure("review","incomplete");
            foreach (var (review,reason) in new[] {
                ("private","json"), ("""{"valid":false}""","rejected"), ("""{"valid":true}""","format"),
                ("""{"valid":true,"card":{"game":"quiz","answer":"private"}}""","invalid") })
            {
                provider.Outputs.Enqueue(Candidate);
                provider.Outputs.Enqueue(review);
                await CheckFailure("validate",reason);
            }
            var noExplanation="""{"game":"quiz","prompt":"Prova?","answer":"Segreta"}""";
            var aliases="""{"game":"quiz","prompt":"Prova?","answer":"Uno","variants":["1","UNÒ","Caffè","CAFFE"],"explanation":"Prova."}""";
            provider.Outputs.Enqueue(noExplanation);
            provider.Outputs.Enqueue("{\"valid\":true,\"card\":"+aliases+"}");
            var repaired=await api.Generate(second,job,ct);
            using(var check=JsonDocument.Parse(provider.Inputs[^1].Input))
            {
                var hint=check.RootElement.GetProperty("validation")[0].GetString()!;
                Check(hint.Contains("spiegazione") && !hint.Contains("Segreta") &&
                    repaired.Card.GetProperty("variants").GetArrayLength()==2,"Diagnosi e varianti equivalenti");
            }
            provider.Outputs.Enqueue(Candidate);
            provider.Outputs.Enqueue("{\"valid\":true,\"card\":"+noExplanation+"}");
            try { await api.Generate(second,job,ct); throw new Exception("Carta errata accettata"); }
            catch(PlanError error) when(error.Report is {} report)
            {
                Check(report.CanReplace() && report.Matches(generated.Model,false) &&
                    report.CardIssue==new CardIssue("explanation") && !error.Message.Contains("Segreta") &&
                    !(report with {CardIssue=new("Segreta")}).Matches(generated.Model,false) &&
                    !(report with {HttpStatus=429}).CanReplace() &&
                    !(report with {Stage="review"}).CanReplace(), "Diagnosi limitata alle regole previste");
            }
            provider.ExpectedModel="gpt-6.9";
            PrepareCard();
            var textCard=await api.Generate(second,job with {Model=provider.ExpectedModel},ct);
            Check(textCard.Model==provider.ExpectedModel && textCard.Report.Matches(textCard.Model,true) &&
                !provider.Inputs[^1].Input.Contains(provider.ExpectedModel) &&
                !provider.Inputs[^2].Input.Contains(provider.ExpectedModel),"Modello del lotto testuale senza metadati nel prompt");
            var songJob=PlanJob.Local("songbook","Pop italiano, anni Novanta") with
            { Difficulty=3, Songbook=new SongRequest(provider.ExpectedModel,[]) };
            provider.Outputs.Enqueue(SongCandidate);
            provider.Outputs.Enqueue("{\"valid\":true,\"card\":"+SongCandidate+"}");
            var song=await api.Generate(second,songJob,ct);
            Check(song.Model==provider.ExpectedModel && song.Report.Matches(song.Model,true) &&
                song.Card.GetProperty("title").GetString()=="Luna piena","Scheda canzone con il modello scelto");
            provider.ExpectedModel=generated.Model;
            var burst = await api.Generate(second, EditorialBurst(provider), ct);
            CheckBurst(burst.Card, provider);
            Check(burst.Report.Matches(generated.Model, true), "Consegna del gruppo dal server personale");
            await TestPeopleStreamAsync(api, second, provider, ct);
            await TestPersonChecks(api, second, provider, ct);
            await TestSketchChecks(api, second, provider, ct);
            var trace=new PlanTrace { Model=generated.Model };
            trace.Begin("generate");
            var timeout=trace.Finish(new OperationCanceledException());
            Check(timeout.Reason=="timeout" && timeout.GenerationMs!=null && timeout.ReviewMs==null,
                "Timeout distinto dalla revisione mai eseguita");
            provider.ExpectedBearer="updated";
            PrepareCard();
            await api.Generate(first,job,ct);
            Check(vault.Find(first)?.Session.Refresh=="rotated" &&
                vault.Find(second)?.Session.Refresh=="second-refresh","Rinnovo isolato");
        }
        using (var vault=new PlanVault(data,keys))
        {
            Check(vault.Find(first)?.Session.Refresh=="rotated","Persistenza del token ruotato");
            var api=new PersonalPlans(vault,plan);
            var expired=vault.Find(second)!;
            vault.Update(second,expired with {Session=expired.Session with {Refresh="",Expires=DateTimeOffset.UtcNow}});
            await ExpectError(()=>api.Generate(second,job,ct),503);
            Check(api.GetStatus(second).NeedsLogin,"Richiesta di nuova autorizzazione");
            api.Issue(second,"Beppe");
            Check(api.GetStatus(second).Pending,"Codice di rinnovo visibile");
            vault.Update(second,expired);
            var before=provider.Revocations;
            await api.Revoke(first,ct);
            Check(provider.Revocations==before+1 && vault.Find(first)==null &&
                api.GetStatus(second).Online,"Revoca del solo primo organizzatore");
            await ExpectError(()=>api.Generate(first,job,ct),503);
        }
        var path=Path.Combine(data,"accounts.bin");
        var changed=File.ReadAllBytes(path);
        changed[^1]^=1;
        File.WriteAllBytes(path,changed);
        try { using var broken=new PlanVault(data,keys); }
        catch (CryptographicException)
        {
            Console.WriteLine("OK: server OAuth, isolamento di due piani, riavvio, rinnovo, revoca e integrità del volume.");
            return;
        }
        throw new InvalidOperationException("Archivio manomesso accettato.");
    }
}
