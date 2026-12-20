using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MoscoGame.Api;

await VoiceTests.Run();
await EchoLeaseTests.Run();

// No real credentials, network calls or Echo commands.
var handler = new CatalogHandler();
using var client = new HttpClient(handler);
AmazonCatalog Catalog(string authorized="true", string device="test-device", string token="Atza|test",string path="") =>
    new(client,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
        ["MOSCO_AMAZON_MUSIC_AUTHORIZED"]=authorized,
        ["MOSCO_AMAZON_MUSIC_DEVICE_ID"]=device,
        ["MOSCO_AMAZON_MUSIC_TOKEN_FILE"]=path,
        ["MOSCO_AMAZON_MUSIC_TOKEN"]=token
    }).Build());

const string title="La città!";
const string artist="Ada-Luna";
foreach (var disabled in new[] {Catalog("false"),Catalog(device:""),Catalog(token:""),Catalog(token:"bad\r\nvalue")})
{
    Assert(!disabled.Configured && (await disabled.Check(title,artist,default)).Status=="unavailable");
}
var catalog = Catalog();
Assert(catalog.Configured);
Assert((await catalog.Check(" ",artist,default)).Status=="unavailable");
try
{
    await catalog.Check(title,artist,new CancellationToken(true));
    throw new Exception("Richiesta annullata ignorata");
}
catch (OperationCanceledException) { }
Assert(handler.Count==0);

async Task<AmazonMatch> Check(string body,string expected,HttpStatusCode status=HttpStatusCode.OK)
{
    handler.Status=status;
    handler.Body=body;
    var before=handler.Count;
    var result=await catalog.Check(title,artist,default);
    Assert(handler.Count==before+1 && result.Status==expected);
    Assert(!result.Message.Contains("Atza|test"));
    if (expected!="matched") Assert(result.Id=="" && result.Artist=="" && result.Title=="");
    return result;
}

// Same singleton and same path, with an external token rotation between calls.
var folder=Directory.CreateTempSubdirectory("mosco-catalog-");
try
{
    var file=Path.Combine(folder.FullName,"token");
    var rotating=Catalog(path:file);
    handler.Status=HttpStatusCode.OK;
    handler.Body="""{"items":[]}""";
    Assert((await rotating.Check(title,artist,default)).Status=="unavailable");
    foreach(var invalid in new[]{"","test\ninjected","test\n\n"," token","è",new string('a',8193)})
    {
        File.WriteAllText(file,invalid);
        Assert((await rotating.Check(title,artist,default)).Status=="unavailable");
    }
    Assert(handler.Count==0);
    File.WriteAllText(file,"Atza|test\n");
    Assert((await rotating.Check(title,artist,default)).Status=="missing");
    File.WriteAllText(file+".new","Atza|next\r\n");
    File.Move(file+".new",file,true);
    handler.ExpectedToken="Atza|next";
    Assert((await rotating.Check(title,artist,default)).Status=="missing");
    File.Delete(file);
    Assert((await rotating.Check(title,artist,default)).Status=="unavailable" && handler.Count==2);
    handler.ExpectedToken="Atza|test";
}
finally { folder.Delete(true); }

var match=await Check("""
    {"items":[
      {"title":"La città (Live)","id":"LIVE","artists":[{"name":"Ada Luna"}]},
      {"title":"LA CITTÀ","id":"RIGHT","artists":[{"name":"Ada Luna"}]}
    ]}
    ""","matched");
Assert(match.Id=="RIGHT" && match.Title=="LA CITTÀ" && match.Artist=="Ada Luna");
foreach (var track in new[] {
    """{"id":"LIVE","title":"La città Live","artists":[{"name":"Ada Luna"}]}""",
    """{"id":"OTHER","title":"La città","artists":[{"name":"Altra cantante"}]}""",
    """{"id":"DUET","title":"La città","artists":[{"name":"Ada Luna"},{"name":"Altra cantante"}]}""",
    """{"id":"PLAIN","title":"La citta","artists":[{"name":"Ada Luna"}]}""",
})
    await Check("{\"items\":["+track+"]}","mismatch");
await Check("""{"items":[]}""","missing");
await Check("""{"items":[{"title":"La città","artists":[{"name":"Ada Luna"}]}]}""","unavailable");
await Check("""{"items":[],"items":[]}""","unavailable");
await Check("""{"error":{"message":"Atza|test"}}""","unavailable");
await Check("broken","unavailable");
await Check(new string(' ',128*1024)+"""{"items":[]}""","unavailable");
foreach (var code in new[] {HttpStatusCode.Redirect,HttpStatusCode.Unauthorized,HttpStatusCode.Forbidden,
    HttpStatusCode.TooManyRequests,HttpStatusCode.ServiceUnavailable})
    await Check("Atza|test","unavailable",code);
Console.WriteLine("OK: ricerca Amazon Music V2 simulata, autorizzazione, confronto e limiti.");

await SourceTests.Run();

static void Assert(bool condition)
{
    if (!condition) throw new Exception("Verifica catalogo Amazon Music non riuscita.");
}

sealed class CatalogHandler : HttpMessageHandler
{
    public string ExpectedToken { get; set; }="Atza|test";
    public int Count { get; private set; }
    public HttpStatusCode Status { get; set; }
    public string Body { get; set; }="";
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        Count++;
        if (request.Method!=HttpMethod.Post ||
            request.RequestUri?.GetLeftPart(UriPartial.Path)!="https://api.music.amazon.com/v2/search/tracks" ||
            !request.RequestUri.Query.Contains("territory=IT") ||
            request.Headers.Authorization?.ToString()!="Bearer "+ExpectedToken ||
            !request.Headers.TryGetValues("X-Amzn-Device-Id",out var device) || device.Single()!="test-device" ||
            request.Headers.Contains("x-api-key") || request.Content?.Headers.ContentType?.MediaType!="application/json")
            throw new Exception("Richiesta non conforme ad Amazon Music Search V2.");
        using var doc=JsonDocument.Parse(await request.Content.ReadAsStringAsync(ct));
        var filters=doc.RootElement.GetProperty("searchFilters");
        if (filters.GetArrayLength()!=2 || filters[0].GetProperty("field").GetString()!="name" ||
            filters[0].GetProperty("query").GetString()!="La città!" ||
            filters[1].GetProperty("field").GetString()!="artistName" ||
            filters[1].GetProperty("query").GetString()!="Ada-Luna")
            throw new Exception("Filtri titolo e artista non validi.");
        return new HttpResponseMessage(Status) {
            RequestMessage=request, Content=new StringContent(Body,Encoding.UTF8,"application/json")
        };
    }
}
