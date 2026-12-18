using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace MoscoGame.Api;

internal sealed record AmazonMatch(string Status, string Title="", string Artist="", string Id="", string Message="");

// Metadata only. The official v2 search is separate from Echo credentials and playback.
public sealed class AmazonCatalog(HttpClient http, IConfiguration config)
{
    private static readonly Uri Search = new("https://api.music.amazon.com/v2/search/tracks"
        + "?territory=IT&first=20&fields%5Btrack%5D=title%2Cid%2Cartists&fields%5Bartist%5D=name");
    private readonly string path = config["MOSCO_AMAZON_MUSIC_TOKEN_FILE"] ?? "";
    private readonly string device = config["MOSCO_AMAZON_MUSIC_DEVICE_ID"] ?? "";
    private readonly bool authorized = string.Equals(config["MOSCO_AMAZON_MUSIC_AUTHORIZED"],"true",StringComparison.OrdinalIgnoreCase);

    private static bool ValidToken(string token) => token.Length is > 0 and <= 8192 &&
        token.All(c=>c is >= '!' and <= '~');

    public bool Configured => authorized && Identifier(device) &&
        (path.Length==0 ? ValidToken(config["MOSCO_AMAZON_MUSIC_TOKEN"] ?? "") : Path.IsPathFullyQualified(path));

    // Reopen on every check so an atomic rename is visible without restarting
    // game. A configured file always wins, even if it is missing or malformed.
    private async Task<string> ReadToken(CancellationToken ct)
    {
        if(path.Length==0) return config["MOSCO_AMAZON_MUSIC_TOKEN"] ?? "";
        await using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,
            4096,FileOptions.Asynchronous|FileOptions.SequentialScan);
        const int max=8192+2; // printable ASCII, optionally followed by LF or CRLF
        var bytes=new byte[max+1];
        int count=await file.ReadAtLeastAsync(bytes,max+1,false,ct);
        if(count>max) return "";
        if(count>0 && bytes[count-1]=='\n')
        {
            count--;
            if(count>0 && bytes[count-1]=='\r') count--;
        }
        return Encoding.UTF8.GetString(bytes,0,count);
    }

    private static bool Identifier(string value) => value.Length is >0 and <=128 &&
        value.All(c=>char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    private static bool Label(string value) => value is { Length: >0 and <=256 } && value.Any(char.IsLetterOrDigit)
        && !value.Contains("://") && !value.Any(c=>char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format);

    // Keep accents, word boundaries and version markers such as Live, Remix and Remastered.
    private static string Key(string value) => Regex.Replace(value.Normalize(NormalizationForm.FormC).ToUpperInvariant(),
        @"[^\p{L}\p{N}\p{M}]+", " ").Trim();

    private static AmazonMatch Unavailable(string reason="Catalogo Amazon Music non disponibile. Riprova più tardi.") =>
        new("unavailable", Message:reason);

    internal async Task<AmazonMatch> Check(string title, string artist, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Configured) return Unavailable("Verifica del catalogo Amazon Music non configurata.");
        if (!Label(title) || !Label(artist)) return Unavailable("Controlla titolo e artista prima della ricerca.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            var token=await ReadToken(limit.Token);
            if(!ValidToken(token)) return Unavailable("Token Amazon Music assente o non valido.");
            using var request = new HttpRequestMessage(HttpMethod.Post, Search);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("X-Amzn-Device-Id",device);
            request.Content = JsonContent.Create(new {
                searchFilters = new[] {new {field="name",query=title},new {field="artistName",query=artist}},
                sortBy="relevance"
            });
            using var response = await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,limit.Token);
            if (response.RequestMessage?.RequestUri != Search) return Unavailable();
            if (response.StatusCode==HttpStatusCode.Unauthorized)
                return Unavailable("Credenziali Amazon Music scadute o non valide.");
            if (response.StatusCode==HttpStatusCode.Forbidden)
                return Unavailable("Accesso al catalogo Amazon Music non autorizzato.");
            if (response.StatusCode==HttpStatusCode.TooManyRequests)
                return Unavailable("Limite di ricerche Amazon Music raggiunto. Riprova più tardi.");
            const int max = 128 * 1024;
            if (response.StatusCode!=HttpStatusCode.OK || response.Content.Headers.ContentLength>max ||
                response.Content.Headers.ContentType?.MediaType!="application/json") return Unavailable();
            await using var stream=await response.Content.ReadAsStreamAsync(limit.Token);
            var buffer=new byte[max+1];
            var count=await stream.ReadAtLeastAsync(buffer,buffer.Length,false,limit.Token);
            if (count>max) return Unavailable();
            using var doc=JsonDocument.Parse(buffer.AsMemory(0,count),new JsonDocumentOptions {
                MaxDepth=12, AllowDuplicateProperties=false
            });
            return Compare(doc.RootElement,title,artist);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { return Unavailable("Tempo scaduto durante la ricerca nel catalogo Amazon Music."); }
        catch (Exception e) when (e is UnauthorizedAccessException or NotSupportedException or HttpRequestException or IOException or JsonException or InvalidOperationException
            or ArgumentException or FormatException)
        { return Unavailable(); }
    }

    private static string Text(JsonElement node,string field) =>
        node.ValueKind==JsonValueKind.Object && node.TryGetProperty(field,out var value) && value.ValueKind==JsonValueKind.String
            ? value.GetString() ?? "" : "";

    private static AmazonMatch Compare(JsonElement root,string title,string artist)
    {
        if (root.ValueKind!=JsonValueKind.Object || root.TryGetProperty("error",out _) ||
            !root.TryGetProperty("items",out var items) || items.ValueKind!=JsonValueKind.Array ||
            items.GetArrayLength()>20) return Unavailable();
        if (items.GetArrayLength()==0) return Text(root,"nextToken").Length>0 ? Unavailable() :
            new("missing",Message:"La ricerca non ha restituito brani nel catalogo italiano.");

        var titleKey=Key(title);
        var artistKey=Key(artist);
        var complete=false;
        foreach (var item in items.EnumerateArray())
        {
            var name=Text(item,"title");
            var id=Text(item,"id");
            if (!Identifier(id) || !Label(name) || !item.TryGetProperty("artists",out var artists) ||
                artists.ValueKind!=JsonValueKind.Array || artists.GetArrayLength() is <1 or >20) continue;
            var credits=artists.EnumerateArray().Select(a=>Text(a,"name")).ToArray();
            if (!credits.All(Label)) continue;
            var performer=string.Join(", ",credits);
            if (!Label(performer)) continue;
            complete=true;
            if (Key(name)==titleKey && Key(performer)==artistKey)
                return new("matched",name,performer,id,"Titolo e artista trovati nel catalogo italiano di Amazon Music.");
        }
        return complete ? new("mismatch",Message:"Nessuna corrispondenza esatta per titolo e artista nei risultati esaminati.")
            : Unavailable();
    }
}
