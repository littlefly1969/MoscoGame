using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace MoscoGame.Plus;

internal static partial class SelfTest
{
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
            Check(api.GetStatus(first) is {Pending:false,NeedsLogin:true,Online:false},"Nessun codice attivo");
            var failed=api.Issue(first,"Ada");
            api.Begin(failed,7070);
            await ExpectError(()=>api.Finish(failed,"wrong-state","unused",ClientId,ct),502);
            Check(api.GetStatus(first) is {Pending:false,NeedsLogin:true,Online:false},"Accesso interrotto");
            var denied=api.Issue(first,"Ada");
            var consent=QueryHelpers.ParseQuery(new Uri(api.Begin(denied,7070).Url).Query);
            provider.SetAuthorization(consent["redirect_uri"].ToString(),consent["nonce"].ToString(),
                consent["code_challenge"].ToString());
            provider.AllowPlan=false;
            await ExpectError(()=>api.Finish(denied,consent["state"].ToString(),
                "simulated-code-"+(provider.ExchangeAttempts+1),ClientId,ct),422);
            provider.AllowPlan=true;
            Check(!api.GetStatus(first).Pending && vault.Find(first)==null,"Permessi del piano mancanti");
            var unused=api.Issue(first,"Ada");
            var ticket=api.Issue(first,"Ada");
            await ExpectError(()=>Task.FromResult(api.Begin(unused,7070)),401);
            var (url,name)=api.Begin(ticket,7070);
            var query=QueryHelpers.ParseQuery(new Uri(url).Query);
            Check(name=="Ada" && query["ext_agent_host_id"]==host,"Host persistente e proprietario");
            provider.SetAuthorization(query["redirect_uri"].ToString(),query["nonce"].ToString(),
                query["code_challenge"].ToString());
            var code="simulated-code-"+(provider.ExchangeAttempts+1);
            provider.ModelMetadata=new string('x',300*1024);
            var model=await api.Finish(ticket,query["state"].ToString(),code,ClientId,ct);
            provider.ModelMetadata="";
            Check(model=="gpt-6.10-pro" && api.GetStatus(first).Online,"Modello e identità del profilo server");
            await ExpectError(()=>api.Finish(ticket,query["state"].ToString(),code,ClientId,ct),401);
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
