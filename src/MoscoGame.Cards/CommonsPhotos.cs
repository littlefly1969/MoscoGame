using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MoscoGame.Core;

namespace MoscoGame.Cards;

/// <summary>Bounded search and downloads from one fixed public repository.
/// The browser supplies search terms or a numeric page ID, never a URL.</summary>
public sealed class CommonsPhotos(HttpClient http)
{
    private const int MaxJson = 256 * 1024, MaxImage = 2 * 1024 * 1024;
    private const string Api = "https://commons.wikimedia.org/w/api.php";
    private const string Properties = "&prop=imageinfo&iiprop=url%7Cmime%7Cthumbmime%7Csize%7Cextmetadata"
        + "&iiurlwidth=640&iiextmetadatafilter=Artist%7CLicenseShortName&format=json&formatversion=2";
    private static readonly SemaphoreSlim Capacity = new(3,3);
    private sealed record Candidate(PhotoCredit Credit, Uri Thumbnail, string Mime);
    public sealed record PhotoSelection(PhotoCredit Credit, string Mime, string Base64);

    public static string SearchTerm(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 100 || value.Any(c => !char.IsLetterOrDigit(c)
            && !char.IsWhiteSpace(c) && c is not ('-' or '\'' or '’')))
            throw new InvalidOperationException("Cerca un soggetto con lettere e numeri (massimo 100 caratteri).");
        return string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public static PhotoCredit ValidateCredit(PhotoCredit credit)
    {
        static bool Safe(string? s, int max) => !string.IsNullOrWhiteSpace(s) && s.Length <= max
            && !s.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)
            && !s.Contains('<') && !s.Contains('>') && !s.Contains("://");
        if (credit.PageId <= 0 || !Safe(credit.Title,200) || !Safe(credit.Author,200)
            || credit.License is not ("CC0" or "Public domain" or "CC BY 4.0" or "CC BY-SA 4.0" or "CC BY 3.0" or "CC BY-SA 3.0"))
            throw new InvalidOperationException("Attribuzione Wikimedia non valida o licenza non supportata.");
        return credit;
    }

    public async Task<PhotoCredit[]> Search(string? input, CancellationToken ct)
    {
        var query = SearchTerm(input);
        return (await Limited(async token =>
            await Lookup(Api + "?action=query&generator=search&gsrnamespace=6&gsrlimit=8&gsrsearch="
                + Uri.EscapeDataString(query + " filetype:bitmap") + Properties, token), ct))
            .Select(c=>c.Credit).ToArray();
    }

    public Task<PhotoSelection> Select(int pageId, CancellationToken ct)
    {
        if (pageId <= 0) throw new InvalidOperationException("Seleziona un identificativo fotografia valido.");
        return Limited(async token =>
        {
            var matches = await Lookup(Api + "?action=query&pageids=" + pageId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + Properties, token);
            var candidate = matches.SingleOrDefault(c=>c.Credit.PageId==pageId)
                ?? throw new InvalidOperationException("Fotografia non disponibile o licenza non supportata.");
            var (bytes,mime) = await Read(candidate.Thumbnail,MaxImage,token);
            var valid = mime == candidate.Mime && (mime == "image/jpeg"
                ? bytes.Length >= 4 && bytes[0]==255 && bytes[1]==216 && bytes[2]==255
                : mime == "image/png" && bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}));
            if (!valid) throw new InvalidOperationException("Il file restituito non è una fotografia JPEG o PNG.");
            return new PhotoSelection(candidate.Credit,mime,Convert.ToBase64String(bytes));
        },ct);
    }

    private static async Task<T> Limited<T>(Func<CancellationToken,Task<T>> action,CancellationToken ct)
    {
        if (!await Capacity.WaitAsync(0,ct))
            throw new InvalidOperationException("Ricerca immagini occupata. Usa un file locale o riprova.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        try { return await action(limit.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new InvalidOperationException("Wikimedia non ha risposto in tempo."); }
        catch (HttpRequestException)
        { throw new InvalidOperationException("Wikimedia non è disponibile."); }
        catch (IOException)
        { throw new InvalidOperationException("Risposta Wikimedia incompleta."); }
        catch (JsonException)
        { throw new InvalidOperationException("Risposta Wikimedia non valida."); }
        finally { Capacity.Release(); }
    }

    private static JsonElement Get(JsonElement j,string name) =>
        j.ValueKind==JsonValueKind.Object && j.TryGetProperty(name,out var x) ? x : default;
    private static string Text(JsonElement j,string name) =>
        Get(j,name).ValueKind==JsonValueKind.String ? Get(j,name).GetString() ?? "" : "";
    private static int Number(JsonElement j,string name) =>
        Get(j,name).ValueKind==JsonValueKind.Number && Get(j,name).TryGetInt32(out var n) ? n : 0;
    private static IEnumerable<JsonElement> Items(JsonElement j) =>
        j.ValueKind==JsonValueKind.Array ? j.EnumerateArray().ToArray() : [];
    private static string Metadata(JsonElement j,string name)
    {
        var value=Text(Get(j,name),"value");
        if(value.Length>12000)return "";
        // Metadata is HTML formatted by Commons. Never return HTML to the UI.
        var plain=WebUtility.HtmlDecode(Regex.Replace(value,"<[^>]*>"," ",RegexOptions.None,TimeSpan.FromMilliseconds(100)));
        return string.Join(' ',plain.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
    }
    private static bool Thumbnail(string input,out Uri uri)
    {
        if(Uri.TryCreate(input,UriKind.Absolute,out var parsed) && parsed.Scheme=="https"
            && parsed.Host=="upload.wikimedia.org" && parsed.IsDefaultPort && parsed.UserInfo==""
            && parsed.Query=="" && parsed.Fragment=="" && parsed.AbsolutePath.StartsWith("/wikipedia/commons/",StringComparison.Ordinal)
            && input.Length<=2048)
        { uri=parsed;return true; }
        uri=null!;return false;
    }

    private async Task<Candidate[]> Lookup(string url,CancellationToken ct)
    {
        var (bytes,mime)=await Read(new Uri(url),MaxJson,ct);
        if(mime!="application/json") throw new InvalidOperationException("Risposta Wikimedia non valida.");
        using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=20,AllowDuplicateProperties=false});
        var list=new List<Candidate>();
        foreach(var page in Items(Get(Get(doc.RootElement,"query"),"pages")).Take(8))
        {
            var info=Items(Get(page,"imageinfo")).FirstOrDefault();
            var meta=Get(info,"extmetadata");
            var type=Text(info,"thumbmime");if(type=="")type=Text(info,"mime");
            var width=Number(info,"thumbwidth");var height=Number(info,"thumbheight");
            if(Number(page,"ns")!=6 || type is not ("image/jpeg" or "image/png")
                || Text(info,"mime") is not ("image/jpeg" or "image/png")
                || width is <1 or >2048 || height is <1 or >2048 || (long)width*height>2000000
                || !Thumbnail(Text(info,"thumburl"),out var uri))continue;
            try
            {
                var credit=ValidateCredit(new PhotoCredit(Number(page,"pageid"),Text(page,"title"),
                    Metadata(meta,"Artist"),Metadata(meta,"LicenseShortName")));
                if(!list.Any(c=>c.Credit.PageId==credit.PageId))list.Add(new(credit,uri,type));
            }
            catch(InvalidOperationException){/* Do not offer unattributed or unsupported files. */}
        }
        return list.ToArray();
    }

    private async Task<(byte[] Bytes,string Mime)> Read(Uri uri,int max,CancellationToken ct)
    {
        // Defense in depth: requests are confined to the two provider hosts;
        // the app's HttpClient additionally disables redirects and cookies.
        if(uri.Scheme!="https" || uri.Host is not ("commons.wikimedia.org" or "upload.wikimedia.org")
            || !uri.IsDefaultPort || uri.UserInfo!="")
            throw new InvalidOperationException("Origine fotografia non consentita.");
        using var req=new HttpRequestMessage(HttpMethod.Get,uri);
        req.Headers.UserAgent.ParseAdd("MoscoGame/1.0 (+https://github.com/littlefly1969/MoscoGame)");
        using var res=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);
        if(!res.IsSuccessStatusCode || res.RequestMessage?.RequestUri != uri)
            throw new InvalidOperationException("Wikimedia non è disponibile o ha rifiutato la richiesta.");
        if(res.Content.Headers.ContentLength>max)throw new InvalidOperationException("File Wikimedia troppo grande.");
        using var input=await res.Content.ReadAsStreamAsync(ct);
        using var output=new MemoryStream();
        var buffer=new byte[16384];
        while(true)
        {
            var count=await input.ReadAsync(buffer,ct);
            if(count==0)break;
            if(output.Length+count>max)throw new InvalidOperationException("File Wikimedia troppo grande.");
            output.Write(buffer,0,count);
        }
        return (output.ToArray(),res.Content.Headers.ContentType?.MediaType ?? "");
    }
}
