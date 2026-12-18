using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using MoscoGame.Cards;
using MoscoGame.Core;

var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);

var lips = CardService.ParseImport("""{"game":"lips","answer":"La mamma balla"}""");
Assert(lips.Prompt == "" && lips.Answer == "La mamma balla", "la frase rimane nel campo riservato");
await ExpectFailure(() => ParseAsync("""
    {"game":"lips","prompt":"Non rivelare","answer":"Non rivelare"}
    """), "prompt vuoto");
await ExpectFailure(() => ParseAsync("""
    {"game":"lips","answer":"Una frase di oltre sei parole diverse"}
    """), "1–6 parole");
var board = CardService.ParseImport("""
    {"game":"discover","prompt":"Un temporale","answer":"Dov’è  finito l’ombrello?"}
    """);
Assert(board.Answer == "Dov’è finito l’ombrello?" && board.Variants.Count == 0, "testo fedele della frase");
await ExpectFailure(() => ParseAsync("""
    {"game":"discover","prompt":"In cucina","answer":"Il pane è in forno","variants":["Cuocio il pane"]}
    """), "senza varianti");
await ExpectFailure(() => ParseAsync("""
    {"game":"discover","prompt":"Soluzione: DOVE E LA MAMMA?","answer":"Dove è la mamma?"}
    """), "indizio");
foreach (var invalid in new[] { "Solo due", "Parola lunghissimissima qui", "Non usare _", "123 prova prova",
    "e e e", "uno due tre quattro cinque sei sette otto nove dieci", "Testo <b> falso", "Mai e\u200bpoi mai" })
    await ExpectFailure(() => ParseAsync(JsonSerializer.Serialize(new { game = "discover", prompt = "Prova", answer = invalid })), "indizio");

var words = CardService.ParseImport("""
    {"id":"fornito","game":"words","prompt":"Ambulanza","forbidden":["sirena","ospedale","barella","soccorso","lampeggiante"]}
    """);
Assert(words.Answer == "Ambulanza" && words.Id != "fornito", "profilo d'importazione");
await ExpectFailure(() => ParseAsync("""
    {"game":"words","prompt":"Scacchiera","forbidden":["scacchiere","pedone","re","regina","torre"]}
    """), "soggetto");
await ExpectFailure(() => ParseAsync("""
    {"game":"words","answer":"Mela","forbidden":["pícca","picca","frutto","seme","albero"]}
    """), "ripetuti");
await ExpectFailure(() => ParseAsync("""
    {"game":"quiz","prompt":"Quanto fa uno più uno? Risposta: due","answer":"Due"}
    """), "contiene la soluzione");
await ExpectFailure(() => ParseAsync("{"), "formato");
await ExpectFailure(() => ParseAsync(new string('a', 1024 * 1024 + 1)), "supera 1 MiB");

var custom = new Card
{
    Game = "morph",
    Answer = "Scatola verde",
    Frames = [Pixel(10), Pixel(20), Pixel(40), Pixel(80)]
};
Assert(CardService.ParseImport(JsonSerializer.Serialize(custom, jsonOptions)).Frames.Count == 4, "PNG validi");
custom.Frames[0] = Pixel(10)[..^8] + "abcdefgh";
await ExpectFailure(() => ParseAsync(JsonSerializer.Serialize(custom, jsonOptions)), "Fotogramma PNG");

var zoomWithMetadata = new Card
{
    Game = "zoom", Answer = "Fiore", Frames = [Pixel(10, true), Pixel(20), Pixel(40), Pixel(80)]
};
await ExpectFailure(() => ParseAsync(JsonSerializer.Serialize(zoomWithMetadata, jsonOptions)), "Fotogramma PNG");
zoomWithMetadata.Frames[0] = Pixel(10);
Assert(CardService.ParseImport(JsonSerializer.Serialize(zoomWithMetadata, jsonOptions)).Frames.Count == 4, "zoom PNG senza metadati");

custom.Frames[0] = Pixel(10);
var packageCards = new[] { custom, zoomWithMetadata, words, lips, board }
    .Select(c=>new PackageCard(c,"Prove",2,"it","Famiglie","Organizzatore","Autorizzata")).ToArray();
Assert(packageCards.Select(c=>CardService.Fingerprint(c.Card)).Distinct().Count()==packageCards.Length,
    "le impronte separano i giochi");
await ExpectFailure(()=>Task.FromResult(CardPackages.Export("Duplicati",[packageCards[0],packageCards[0]])),"duplicate");
var exported = CardPackages.Export("Mazzo di prova", packageCards);
var preview = CardPackages.Preview(exported);
Assert(preview.Rows.Count == packageCards.Length && preview.Rows.All(row => row.Error is null), "pacchetto con immagini");
var approved = CardPackages.Approve(preview, [1, preview.Rows.Count], "Valentina");
Assert(approved.Count == 2 && approved.All(item => item.Info.Reviewer == "Valentina"), "approvazione selettiva");
await ExpectFailure(() => Task.FromResult(CardPackages.Preview(exported.Replace("Prove", "Teatro"))), "checksum");

// Personal subscription. Both passes carry immutable constraints in addition to
// editable instructions. The public service and connector validate the same wire format.
// A visual challenge can only use personal images. No legacy generated shapes or trusted SVGs.
foreach (var game in new[]{"morph","zoom","portrait"})
{
    await ExpectFailure(()=>Task.FromResult(PlanCards.GenerationPrompt(game)), "");
    await ExpectFailure(()=>Task.FromResult(PlanCards.ReviewPrompt(game)), "");
    await ExpectFailure(()=>Task.FromResult(PlanCards.ParseDeck(game,
        JsonSerializer.Serialize(new{game,answer="Fiore",shapes=Array.Empty<int>()}))), "");
    await ExpectFailure(()=>Task.FromResult(PlanCards.Parse(game,JsonSerializer.Serialize(custom,jsonOptions))), "");
}
var svg = new Card {Game="morph", Answer="Quadrato", Frames=Enumerable.Repeat("data:image/svg+xml;base64,PHN2Zy8+",4).ToList()};
await ExpectFailure(()=>ParseAsync(JsonSerializer.Serialize(svg,jsonOptions)), "PNG");
await ExpectFailure(()=>Task.FromResult(CardPackages.Export("Prove",[packageCards[0] with {Card=svg}])), "PNG");

const string objectOne = """
    {"game":"words","answer":"Caffè","forbidden":["tazza","espresso","bar","zucchero","moka"]}
    """;
const string objectTwo = """
    {"game":"words","answer":"Faro","forbidden":["luce","porto","navi","torre","costa"]}
    """;
string Batch(params string[] data) => "{\"game\":\"words\",\"cards\":[" + string.Join(',', data) + "]}";

var fixtures = new Dictionary<string, string>
{
    ["quiz"] = """{"game":"quiz","prompt":"Quanto fa due più tre?","answer":"cinque","explanation":"2 + 3 = 5."}""",
    ["draw"] = """{"game":"draw","answer":"Ruota","explanation":"Cerchio con mozzo e raggi."}""",
    ["words"] = Batch(objectOne, objectTwo),
    ["lips"] = """{"game":"lips","answer":"La mamma balla"}""",
    ["discover"] = """{"game":"discover","prompt":"Spuntino","answer":"Il pane è in forno"}""",
    ["music"] = """{"choiceId":"track_42"}""",
    ["guillotine"] = """{"game":"guillotine","answer":"Bianco","items":["Neve","Vino","Bandiera","Capelli","Foglio"],"explanation":"Neve bianca, vino bianco, bandiera bianca, capelli bianchi e foglio bianco."}""",
    ["mime"] = """{"game":"mime","answer":"Fare la pizza","explanation":"Mimare senza parole."}""",
    ["person"] = """{"game":"person","answer":"Marie Curie","variants":["Curie"],"items":["Nacqui a Varsavia","Studiai a Parigi","Studiai la radioattività","Contribuii a isolare il radio","Ricevetti due Nobel"],"explanation":"Nobel 1903 e 1911."}""",
    ["order"] = """{"game":"order","prompt":"Ordina per distanza crescente dal Sole.","items":["Mercurio","Venere","Terra","Marte"],"answer":"Mercurio → Venere → Terra → Marte","explanation":"Primi quattro pianeti del Sistema solare."}"""
};
foreach (var (game, payload) in fixtures)
{
    Assert(PlanCards.DefaultInstructions(game).Length is > 30 and <= 1200, "istruzioni modificabili");
    foreach (var prompt in new[] { PlanCards.GenerationPrompt(game), PlanCards.ReviewPrompt(game) })
        Assert(new[] { "explicitContent", "adultsOnly", "audience", "topic", "difficulty", "instructions" }.All(s => prompt.Contains(s)),
            "vincoli comuni in entrambi i passaggi");
    Assert(PlanCards.ReviewPrompt(game).Contains("\"valid\":true,\"card\":"), "revisione con risultato corretto");
    var planned = PlanCards.ParseDeck(game, payload);
    Assert(planned.Count == (game == "words" ? 2 : 1) && planned.All(c => c.Game == game), "profilo " + game);
    if (game == "music")
    {
        Assert(planned[0].Id == "track_42" && planned[0].Answer == "", "solo id opaco per la musica");
        continue;
    }
    foreach (var playable in planned)
    {
        var imported = CardService.ParseImport(JsonSerializer.Serialize(playable, jsonOptions));
        Assert(imported.Answer == playable.Answer, "carta direttamente importabile");
    }
}
var song=new SongSheet("L’estate","Banda Blu","Pop",1995,2,
    ["Una chitarra apre il brano.","Un gruppo italiano.","Ha vinto un premio.","Parla del mare.","Evoca una stagione."],
    ["Fu registrata a Roma."]);
var songRequest=new SongRequest("gpt-test",["Inverno"]);
var songJson=JsonSerializer.SerializeToElement(song,jsonOptions);
var reviewedSong=SongSheet.Read(songJson,songRequest,2);
Assert(reviewedSong.Title==song.Title && reviewedSong.Clues.SequenceEqual(song.Clues) &&
    reviewedSong.Facts.SequenceEqual(song.Facts),"scheda canzone completa");
foreach (var invalid in new[]
{
    song with {Artist=" "}, song with {Title="Titolo - Artista"}, song with {Genre="<rock>"},
    song with {Year=DateTime.UtcNow.Year+1}, song with {Difficulty=4}, song with {Clues=song.Clues[..4]},
    song with {Clues=["Indovina l'Estate!",..song.Clues[1..]]},
    song with {Clues=["Il brano della Bànda Blu.",..song.Clues[1..]]},
    song with {Clues=["Un gruppo italiano!",..song.Clues[1..]]},
    song with {Facts=[]}, song with {Facts=["Uno","Due","Tre","Quattro"]},
    song with {Facts=["Verificato su Amazon Music."]}, song with {Facts=[song.Clues[0]]},
    song with {Facts=["https://example.invalid"]}, song with {Facts=[new string('a',241)]}
})
    await ExpectFailure(() => Task.FromResult(SongSheet.Read(JsonSerializer.SerializeToElement(invalid,jsonOptions),songRequest,2)), "");
await ExpectFailure(() => Task.FromResult(SongSheet.Read(songJson,songRequest,3)),"Difficoltà");
await ExpectFailure(() => Task.FromResult(SongSheet.Read(songJson,songRequest with {Exclude=["L'ESTATE — banda blu"]},2)),"esclusioni");
await ExpectFailure(() => Task.FromResult(SongSheet.Read(songJson,songRequest with {Model="modello non valido"},2)),"Modello");
var forged=JsonSerializer.SerializeToElement(new { song.Title,song.Artist,song.Genre,song.Year,song.Difficulty,
    song.Clues,song.Facts,amazonVerified=true },jsonOptions);
await ExpectFailure(() => Task.FromResult(SongSheet.Read(forged,songRequest,2)),"Formato");

var echoSong = PlanCards.Parse("echoSong", """{"title":"L’estate","artist":"Banda Blu"}""");
Assert(echoSong.Game=="music" && echoSong.Answer=="L’estate" && echoSong.Explanation=="Banda Blu", "titolo e artista per Echo");
Assert(PlanCards.ParseDeck("words", objectOne).Count == 1, "singola carta parole");
foreach (var (game, payload) in new (string, string)[]
{
    ("quiz", """{"game":"quiz","answer":"due","prompt":"Quanto fa uno più uno?"}"""),
    ("draw", fixtures["lips"]),
    ("lips", """{"game":"lips","answer":"Ciao","answer":"Salve"}"""),
    ("echoSong", """{"title":"Nome","artist":"Banda","command":"next"}"""),
    ("echoSong", """{"title":"Nome","artist":"https://example.test/"}"""),
    ("echoSong", """{"title":"Nome","artist":"Banda\nBlu"}"""),
    ("echoSong", """{"title":"Nome","artist":"  "}"""),
    ("echoSong", """{"choiceId":"t1"}"""),
    ("music", """{"choiceId":"foo","answer":"Inventata"}"""),
    ("music", """{"choiceId":"https://example.test/track"}"""),
    ("words", Batch()),
    ("words", Batch(objectOne, objectOne.Replace("Caffè", "CAFFE"))),
    ("words", Batch(Enumerable.Repeat(objectTwo, 9).ToArray())),
    ("words", Batch(objectOne, fixtures["draw"])),
    ("guillotine", fixtures["guillotine"].Replace("\"Foglio\"", "\"Neve\"")),
    ("person", fixtures["person"].Replace("Studiai a Parigi", "Mi chiamavo Marie Curie")),
    ("order", fixtures["order"].Replace("Mercurio → Venere → Terra → Marte", "Marte → Terra → Venere → Mercurio")),
    ("order", fixtures["order"].Replace("\"Marte\"]", "\"Terra\"]")),
})
    await ExpectFailure(() => Task.FromResult(PlanCards.ParseDeck(game, payload)), "");

// Wikimedia network protocol tests use a fixed synthetic photo, never the live API.
const string commons = """
    {"query":{"pages":[
      {"pageid":42,"ns":6,"title":"File:Flower.jpg","imageinfo":[{"mime":"image/jpeg","thumbmime":"image/png",
      "thumbwidth":640,"thumbheight":480,"thumburl":"https://upload.wikimedia.org/wikipedia/commons/thumb/a/ab/Flower.jpg/640px-Flower.png",
      "extmetadata":{"Artist":{"value":"<a href='https://example.test'>Ada &amp; Bob</a>"},"LicenseShortName":{"value":"CC BY-SA 4.0"}}}]},
      {"pageid":43,"ns":6,"title":"File:Bad.png","imageinfo":[{"mime":"image/png","thumbwidth":640,"thumbheight":480,
      "thumburl":"https://upload.wikimedia.org.evil.test/wikipedia/commons/file.png",
      "extmetadata":{"Artist":{"value":"Ada"},"LicenseShortName":{"value":"CC BY 4.0"}}}]},
      {"pageid":44,"ns":6,"title":"File:Unknown.png","imageinfo":[{"mime":"image/png","thumbwidth":640,"thumbheight":480,
      "thumburl":"https://upload.wikimedia.org/wikipedia/commons/file.png",
      "extmetadata":{"Artist":{"value":"Ada"},"LicenseShortName":{"value":"All rights reserved"}}}]}
    ]}}
    """;
var photoBytes = Convert.FromBase64String(Pixel(50).Split(',')[1]);
var photoHttp = new PhotoReplies(commons, photoBytes);
using var photoClient = new HttpClient(photoHttp);
var photos = new CommonsPhotos(photoClient);
await ExpectFailure(() => photos.Search("https://127.0.0.1", default), "");
await ExpectFailure(() => photos.Select(0, default), "");
Assert(photoHttp.Count == 0, "validazione prima della rete");
var choices = await photos.Search("Fiore rosso", default);
Assert(choices.Length == 1 && choices[0].PageId == 42 && choices[0].Author == "Ada & Bob"
    && !JsonSerializer.SerializeToElement(choices[0],jsonOptions).TryGetProperty("wikipedia",out _),
    "Commons disponibile anche senza Wikipedia, con origine, licenza e attribuzione testuale verificate");
var selected = await photos.Select(42, default);
Assert(selected.Credit == new PhotoCredit(42, "File:Flower.jpg", "Ada & Bob", "CC BY-SA 4.0") && selected.Mime == "image/png"
    && Convert.FromBase64String(selected.Base64).SequenceEqual(photoBytes), "download Commons limitato");
await ExpectFailure(() => photos.Select(43, default), "");
Assert(photoHttp.Downloads == 1, "nessun download da host non consentito");
using var oversizeClient = new HttpClient(new PhotoReplies(commons, new byte[2*1024*1024+1]));
await ExpectFailure(() => new CommonsPhotos(oversizeClient).Select(42, default), "grande");
using var redirectClient = new HttpClient(new PhotoReplies(commons, photoBytes, redirect: true));
await ExpectFailure(() => new CommonsPhotos(redirectClient).Select(42, default), "Wikimedia");

const string italianPages = """
    {"query":{"pages":[
      {"pageid":101,"ns":0,"index":1,"pageimage":"Garden_rose.jpg","thumbnail":{"source":"https://example.test/never"}},
      {"pageid":102,"ns":0,"index":2,"pageimage":"Unknown.png"},
      {"pageid":103,"ns":0,"index":3,"pageimage":"Bad.png"}
    ]}}
    """;
const string englishPages = """
    {"query":{"pages":[
      {"pageid":201,"ns":0,"index":1,"pageimage":"Flower.jpg"},
      {"pageid":202,"ns":0,"index":2,"pageimage":"Garden_rose.jpg"},
      {"pageid":203,"ns":0,"index":3,"pageimage":"No.png|File:Injected.jpg"}
    ]}}
    """;
var garden = commons.Replace("Flower.jpg", "Garden rose.jpg").Replace("\"pageid\":42", "\"pageid\":45");
var directPhotos = commons.Replace("Unknown.png", "Extra.png").Replace("All rights reserved", "CC0");
var wikiHttp = new PhotoReplies(commons, photoBytes, api: uri =>
{
    var query = Uri.UnescapeDataString(uri.Query);
    if (uri.Host == "commons.wikimedia.org")
    {
        if (query.Contains("generator=search")) return directPhotos;
        if (query.Contains("&pageids=45&")) return garden;
        Assert(query.Contains("&titles=File:Garden rose.jpg|File:Unknown.png|File:Bad.png&"),
            "un solo lotto Commons per le foto mancanti, senza duplicati o titoli iniettati");
        return garden;
    }
    Assert(query.Contains("gsrsearch=Fiore rosso&") && query.Contains("prop=pageimages")
        && query.Contains("pilicense=free"), "ricerca delle immagini principali libere di Wikipedia");
    return uri.Host == "it.wikipedia.org" ? italianPages : englishPages;
});
using var wikiClient = new HttpClient(wikiHttp);
var wikiPhotos = new CommonsPhotos(wikiClient);
var combined = await wikiPhotos.Search("Fiore rosso", default);
Assert(wikiHttp.Count == 4 && wikiHttp.Downloads == 0, "ricerca aggregata senza download delle immagini");
Assert(combined.Select(item => item.PageId).SequenceEqual([45,42,44])
    && combined[0].Wikipedia == "it" && combined[1].Wikipedia == "en" && combined[2].Wikipedia is null,
    "prima Wikipedia italiana e inglese, poi Commons senza perdere risultati");
var wikiSelected = await wikiPhotos.Select(combined[0].PageId, default);
Assert(wikiHttp.Count == 6 && wikiHttp.Downloads == 1 && wikiSelected.Credit.PageId == 45
    && wikiSelected.Credit.Author == "Ada & Bob" && wikiSelected.Credit.Title == "File:Garden rose.jpg",
    "il download di una foto scoperta su Wikipedia usa l’identificativo e i crediti verificati da Commons");
using var partialClient = new HttpClient(new PhotoReplies(commons, photoBytes, api: uri => uri.Host switch
{
    "it.wikipedia.org" => "{",
    "en.wikipedia.org" => englishPages,
    _ => uri.Query.Contains("titles=") ? commons : throw new HttpRequestException()
}));
var partial = await new CommonsPhotos(partialClient).Search("Fiore rosso", default);
Assert(partial.Length == 1 && partial[0].PageId == 42 && partial[0].Wikipedia == "en",
    "Wikipedia inglese funziona anche con risposta italiana malformata e ricerca Commons indisponibile");
using var failedClient = new HttpClient(new PhotoReplies(commons, photoBytes, api: _ => """{"error":{"code":"maxlag"}}"""));
await ExpectFailure(() => new CommonsPhotos(failedClient).Search("Fiore rosso", default), "Wikimedia");

var credited = new Card { Game="zoom", Answer="Fiore", Frames=[Pixel(10),Pixel(20),Pixel(40),Pixel(80)],
    PhotoCredit=selected.Credit };
var savedPhoto=CardService.ParseImport(JsonSerializer.Serialize(credited,jsonOptions));
Assert(savedPhoto.PhotoCredit==selected.Credit,"attribuzione persistente");
credited.PhotoCredit=selected.Credit with { License="All rights reserved" };
await ExpectFailure(() => ParseAsync(JsonSerializer.Serialize(credited,jsonOptions)), "licenza");

Console.WriteLine("Verifiche carte superate. Importazione, pacchetti, generazione, immagini personali e regole delle prove.");

static Task<Card> ParseAsync(string json) => Task.FromResult(CardService.ParseImport(json));

static async Task ExpectFailure(Func<Task> action, string message)
{
    try
    {
        await action();
    }
    catch (InvalidOperationException failure) when (failure.Message.Contains(message, StringComparison.OrdinalIgnoreCase))
    {
        return;
    }
    throw new Exception($"Errore atteso: {message}");
}

static void Assert(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
}

static string Pixel(byte shade, bool metadata = false)
{
    using var file = new MemoryStream();
    file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
    WriteChunk(file, "IHDR"u8, [0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0]);
    if (metadata) WriteChunk(file, "tEXt"u8, "Answer\0Fiore"u8);
    using var data = new MemoryStream();
    using (var zlib = new ZLibStream(data, CompressionLevel.SmallestSize, true))
        zlib.Write(new byte[] { 0, 0, shade, 0 });
    WriteChunk(file, "IDAT"u8, data.ToArray());
    WriteChunk(file, "IEND"u8, []);
    return "data:image/png;base64," + Convert.ToBase64String(file.ToArray());
}

static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
{
    Span<byte> integer = stackalloc byte[4];
    BinaryPrimitives.WriteInt32BigEndian(integer, data.Length);
    output.Write(integer);
    output.Write(type);
    output.Write(data);
    uint crc = 0xffffffff;
    foreach (var value in type.ToArray().Concat(data.ToArray()))
    {
        crc ^= value;
        for (var bit = 0; bit < 8; bit++)
            crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
    }
    BinaryPrimitives.WriteUInt32BigEndian(integer, ~crc);
    output.Write(integer);
}

sealed class PhotoReplies(string json, byte[] image, bool redirect=false, Func<Uri,string>? api=null) : HttpMessageHandler
{
    public int Count { get; private set; }
    public int Downloads { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        Count++;
        if(request.Method!=HttpMethod.Get || request.RequestUri?.Scheme!="https"
            || request.Headers.Authorization!=null || request.Headers.UserAgent.Count==0)
            throw new Exception("Richiesta Commons inattesa.");
        HttpResponseMessage response;
        if(request.RequestUri.Host is "commons.wikimedia.org" or "it.wikipedia.org" or "en.wikipedia.org")
        {
            if(request.RequestUri.AbsolutePath!="/w/api.php")throw new Exception("API inattesa.");
            var answer = api != null ? api(request.RequestUri) : request.RequestUri.Host=="commons.wikimedia.org"
                ? json : throw new HttpRequestException("Wikipedia non disponibile.");
            response=new(HttpStatusCode.OK){Content=new StringContent(answer,Encoding.UTF8,"application/json")};
        }
        else if(request.RequestUri.Host=="upload.wikimedia.org")
        {
            Downloads++;
            response=new(redirect?HttpStatusCode.Redirect:HttpStatusCode.OK){Content=new ByteArrayContent(image)};
            response.Content.Headers.ContentType=new("image/png");
            if(redirect)response.Headers.Location=new Uri("https://example.test/private");
        }
        else throw new Exception("Richiesta esterna non autorizzata.");
        response.RequestMessage=request;
        return Task.FromResult(response);
    }
}
