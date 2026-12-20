using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace MoscoGame.Plus;

internal static class ServerHost
{
    internal sealed record Binding(string Id);
    internal sealed record Issue(string Id,string Name);
    internal sealed record Begin(string Token,int Port);
    internal sealed record Finish(string Token,string State,string Code,string ClientId);
    internal sealed record Generate(string Id,PlanJob Job);

    internal static async Task<int> Run()
    {
        if (!OperatingSystem.IsLinux()) return 2;
        var path=Environment.GetEnvironmentVariable("MOSCO_PLAN_SOCKET")??"/run/mosco-ai/plan.sock";
        var data=Environment.GetEnvironmentVariable("MOSCO_PLAN_DATA")??"/var/lib/mosco-ai";
        var key=Environment.GetEnvironmentVariable("MOSCO_PLAN_KEY_DIR")??"/var/lib/mosco-key";
        using var vault=new PlanVault(data,key);
        using var http=new HttpClient(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false})
            {Timeout=TimeSpan.FromSeconds(120),MaxResponseContentBufferSize=256*1024};
        var plans=new PersonalPlans(vault,new OpenAiPlan(http));

        var builder=WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        File.Delete(path);
        builder.WebHost.ConfigureKestrel(server=>
        {
            server.Configure(new ConfigurationBuilder().Build(),reloadOnChange:false);
            server.Limits.MaxRequestBodySize=MoscoGame.Cards.EditorialRequest.MaxJobBytes;
            server.ListenUnixSocket(path);
        });
        await using var app=builder.Build();
        app.Use(async (ctx,next)=>
        {
            try { await next(); }
            catch (Exception ex) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
            {
                // Never relay provider errors, OAuth responses, credentials or card text to logs.
                var problem=ex as PlanError??new PlanError(503,"Operazione ChatGPT non riuscita. Controlla il piano e riprova.");
                ctx.Response.StatusCode=problem.Status;
                if (problem.Report is {} report)
                    Console.Error.WriteLine($"{report.Describe()} {report.TotalMs} ms");
                await ctx.Response.WriteAsJsonAsync(new {error=problem.Message,report=problem.Report});
            }
        });
        app.MapPost("/catalog",(Binding body,CancellationToken ct)=>plans.Catalog(body.Id,ct));
        app.MapPost("/models",(Binding body,CancellationToken ct)=>plans.Models(body.Id,ct));
        app.MapPost("/status",(Binding body)=>plans.GetStatus(body.Id));
        app.MapPost("/issue",(Issue body)=>new {token=plans.Issue(body.Id,body.Name)});
        app.MapPost("/start",(Begin body)=>
        {
            var (url,name)=plans.Begin(body.Token,body.Port);
            return new {url,name};
        });
        app.MapPost("/finish",(Finish body,CancellationToken ct)=>
            plans.Finish(body.Token,body.State,body.Code,body.ClientId,ct));
        app.MapPost("/revoke",async (Binding body,CancellationToken ct)=>
        {
            await plans.Revoke(body.Id,ct);
            return new {revoked=true};
        });
        app.MapPost("/generate",async (Generate body,CancellationToken ct)=>
        {
            var (card,model,report)=await plans.Generate(body.Id,body.Job,ct);
            return new {card,model,reviewed=true,report};
        });
        await app.StartAsync();
        File.SetUnixFileMode(path,UnixFileMode.UserRead|UnixFileMode.UserWrite);
        Console.WriteLine("Servizio ChatGPT personale pronto sul socket privato.");
        await app.WaitForShutdownAsync();
        return 0;
    }
}
