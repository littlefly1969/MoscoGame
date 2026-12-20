using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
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
// A previously importable sequence of valid PNGs must now be rejected, just
// like a client trying to supply its own internal portrait frame keys.
await ExpectFailure(() => ParseAsync(JsonSerializer.Serialize(custom, jsonOptions)), "Personaggi");
await ExpectFailure(() => ParseAsync("""{"game":"morph","answer":"Ada"}"""), "Personaggi");
await ExpectFailure(() => ParseAsync(JsonSerializer.Serialize(new
{
    game = "morph", answer = "Ada", frames = Enumerable.Range(1,4).Select(i => $"portrait:{i:x32}")
})), "Personaggi");
await ExpectFailure(() => ParseAsync(JsonSerializer.Serialize(new
{
    game = "draw", answer = "Fiore", frames = custom.Frames
})), "fotogrammi");

var packageCards = new[] { words, lips, board }
    .Select(c=>new PackageCard(c,"Prove",2,"it","Famiglie","Organizzatore","Autorizzata")).ToArray();
Assert(packageCards.Select(c=>CardService.Fingerprint(c.Card)).Distinct().Count()==packageCards.Length,
    "le impronte separano i giochi");
await ExpectFailure(()=>Task.FromResult(CardPackages.Export("Duplicati",[packageCards[0],packageCards[0]])),"duplicate");
var exported = CardPackages.Export("Mazzo di prova", packageCards);
var preview = CardPackages.Preview(exported);
Assert(preview.Rows.Count == packageCards.Length && preview.Rows.All(row => row.Error is null), "pacchetto di prove testuali");
var approved = CardPackages.Approve(preview, [1, preview.Rows.Count], "Valentina");
Assert(approved.Count == 2 && approved.All(item => item.Info.Reviewer == "Valentina"), "approvazione selettiva");
await ExpectFailure(() => Task.FromResult(CardPackages.Preview(exported.Replace("Prove", "Teatro"))), "checksum");

var imageEntry = packageCards[0] with { Card = custom };
await ExpectFailure(() => Task.FromResult(CardPackages.Export("Prove", [imageEntry])), "Personaggi");
// Mixed legacy packages keep their eligible rows, even if an old image is present.
var cards = new[] { imageEntry, packageCards[0] };
var sha256 = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(cards,jsonOptions)));
var legacy = CardPackages.Preview(JsonSerializer.Serialize(new
{
    manifest = new { version = 1, name = "Precedente", sha256, count = 2 }, cards
}, jsonOptions));
Assert(legacy.Rows[0].Error?.Contains("Personaggi") == true && legacy.Rows[1].Error is null, "importazione selettiva");
await ExpectFailure(() => Task.FromResult(CardPackages.Approve(legacy, [1], "Anna")), "approvata");
Assert(CardPackages.Approve(legacy, [2], "Anna").Single().Card.Game == "words", "carta ancora utilizzabile");

// Personal subscription. Both passes carry immutable constraints in addition to
// editable instructions. The public service and connector validate the same wire format.
// The connector cannot create portrait frames or approve images.
foreach (var game in new[]{"morph","portrait"})
{
    await ExpectFailure(()=>Task.FromResult(PlanCards.GenerationPrompt(game)), "");
    await ExpectFailure(()=>Task.FromResult(PlanCards.ReviewPrompt(game)), "");
    await ExpectFailure(()=>Task.FromResult(PlanCards.ParseDeck(game,
        JsonSerializer.Serialize(new{game,answer="Fiore",shapes=Array.Empty<int>()}))), "");
    await ExpectFailure(()=>Task.FromResult(PlanCards.Parse(game,JsonSerializer.Serialize(custom,jsonOptions))), "");
}
var svg = new Card {Game="morph", Answer="Quadrato", Frames=Enumerable.Repeat("data:image/svg+xml;base64,PHN2Zy8+",4).ToList()};
await ExpectFailure(()=>ParseAsync(JsonSerializer.Serialize(svg,jsonOptions)), "Personaggi");
await ExpectFailure(()=>Task.FromResult(CardPackages.Export("Prove",[packageCards[0] with {Card=svg}])), "Personaggi");

const string objectOne = """
    {"game":"words","answer":"Caffè","forbidden":["tazza","espresso","bar","zucchero","moka"]}
    """;
const string objectTwo = """
    {"game":"words","answer":"Faro","forbidden":["luce","porto","navi","torre","costa"]}
    """;
string Batch(params string[] data) => "{\"game\":\"words\",\"cards\":[" + string.Join(',', data) + "]}";

var wordRequest = new WordRequest(6, ["Ada Lovelace"]);
var wordGroup = WordBatch.Inspect(Batch(objectOne, objectOne.Replace("Caffè", "CAFFE"),
    objectTwo.Replace("costa", "portò"), objectTwo.Replace("costa", "fari"),
    objectTwo.Replace("Faro", "Ada Lovelace"), objectTwo), wordRequest);
Assert(wordGroup.RequireCards().Select(c => c.Answer).SequenceEqual(["Caffè", "Faro"]) &&
    wordGroup.Skipped.SequenceEqual([new(2,"duplicate"),new(3,"terms"),new(4,"reveal"),new(5,"duplicate")]),
    "Recupero delle sole parole valide, in ordine e senza duplicati");
var historical = """{"game":"words","answer":"Giulio Cesare","forbidden":["Impero","Cesare","Roma","Bruto","marzo"]}""";
var mixedWords = WordBatch.Inspect(Batch(historical, "null", objectTwo.Replace("costa","https://example.test"),
    objectOne.Replace("\"answer\":","\"answer\":\"Falso\",\"answer\":"), objectOne), wordRequest);
Assert(mixedWords.Cards.Single().Answer=="Caffè" && mixedWords.Skipped.Count==4 &&
    mixedWords.Skipped[0]==new WordIssue(1,"reveal"), "Nome proprio e campi non ammessi isolati");
await ExpectFailure(() => Task.FromResult(WordBatch.Inspect(Batch(historical),wordRequest).RequireCards()), "Carta 1");
foreach (var malformed in new[] { Batch(), Batch(Enumerable.Repeat(objectTwo,9).ToArray()),
    Batch(objectTwo).Replace("\"cards\":","\"cards\":[],\"cards\":"), Batch(objectTwo).Replace("\"cards\":","\"extra\":1,\"cards\":"), "[]", "{" })
    await ExpectFailure(() => Task.FromResult(WordBatch.Inspect(malformed,wordRequest)), "gruppo");
var wordReport = new PlanReport("prova","validate","invalid",null,null,0) { WordIssue=new(2,"terms") };
Assert(wordReport.Matches("prova",false) && wordReport.Describe().Contains("cinque termini") &&
    !(wordReport with { WordIssue=new(2,"testo esterno") }).Matches("prova",false) &&
    !(wordReport with { WordIssue=new(9,"terms") }).Matches("prova",false), "Diagnostica parole limitata");

var quizReport = new PlanReport("prova","validate","rejected",null,null,0) { QuizIssue=new("group",2,1,1) };
Assert(quizReport.Matches("prova",false) && quizReport.Describe().Contains("difficoltà diversa") &&
    !quizReport.Matches("prova",true) && !(quizReport with { QuizIssue=new("group",7,1,1) }).Matches("prova",false) &&
    !(quizReport with { QuizIssue=new("group",-1,2) }).Matches("prova",false) &&
    !(quizReport with { QuizIssue=new("testo esterno") }).Matches("prova",false), "Diagnostica domande limitata");
Assert(PlanCards.DefaultInstructions("quiz").Contains("solo se richiesti") &&
    PlanCards.EffectiveInstructions("quiz","Crea enigmi di logica.")=="Crea enigmi di logica." &&
    PlanCards.EditorialPrompt("quiz",true,true).Contains("problemi di logica"),
    "Cultura generale senza enigmi impliciti, istruzioni personali conservate");

var fixtures = new Dictionary<string, string>
{
    ["quiz"] = """{"game":"quiz","prompt":"Quanto fa due più tre?","answer":"cinque","explanation":"2 + 3 = 5."}""",
    ["draw"] = """{"game":"draw","answer":"Ruota","explanation":"Cerchio con mozzo e raggi."}""",
    ["words"] = Batch(objectOne, objectTwo),
    ["lips"] = """{"game":"lips","answer":"La mamma balla"}""",
    ["discover"] = """{"game":"discover","prompt":"Spuntino","answer":"Il pane è in forno"}""",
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
    foreach (var playable in planned)
    {
        var imported = CardService.ParseImport(JsonSerializer.Serialize(playable, jsonOptions));
        Assert(imported.Answer == playable.Answer, "carta direttamente importabile");
    }
}
var planningRequest = new EditorialRequest(["Dante | autore | Commedia"], [], PlanCount: 120);
planningRequest.Validate("quiz");
foreach (var badRequest in new[] {
    planningRequest with { Memory = null! }, planningRequest with { Memory = [new string('x', 241)] },
    planningRequest with { Memory = Enumerable.Repeat("a", 2001).ToArray() },
    planningRequest with { Memory = ["riga\nnuova"] }, planningRequest with { Country = "USA" },
    planningRequest with { PlanCount = 121 }, planningRequest with { Attempt = -1 },
    planningRequest with { Count = 2 }, planningRequest with { Topics = ["uno | due | tre"] },
    planningRequest with { PlanCount = 0, Count = 9 }, planningRequest with { PlanCount = 0, Topics = ["uno | | tre"] }
})
    await ExpectFailure(() => { badRequest.Validate("quiz"); return Task.CompletedTask; }, "editoriali");
var longTopics = Enumerable.Range(1,120).Select(i => $"Autore {i} | {new string('x', 135)} | Opera {i}").ToArray();
var longPlan = JsonSerializer.SerializeToElement(new { topics = longTopics });
Assert(longPlan.GetRawText().Length > PlanCards.MaxCardChars &&
    longPlan.GetRawText().Length < PlanCards.MaxOutputChars(null,planningRequest) &&
    planningRequest.ReadPlan(longPlan, "quiz").SequenceEqual(longTopics), "Piano di 120 voci senza tagli");
var importedQuiz = planningRequest with { Memory = ["Qual è la capitale della Francia? | Parigi"] };
var directions = JsonSerializer.SerializeToElement(new { topics = new[] {
    "Francia | capitale | Parigi", "Parigi | capitale | Francia", "Torre Eiffel | città | Parigi" } });
Assert(importedQuiz.ReadPlan(directions, "quiz").SequenceEqual(["Torre Eiffel | città | Parigi"]),
    "Stesso fatto e inverso esclusi, risposta comune consentita per un fatto diverso");
var songAssignment = new EditorialRequest([], ["Interprete | brano | Prima metà"]);
Assert(songAssignment.Allows("songbook", "Prima META", "Interprete") &&
    !songAssignment.Allows("songbook", "Prima metà", "Omonimo"), "Verifica congiunta di titolo e artista");
foreach (var game in fixtures.Keys.Concat(new[]{"sketch", "people", "songbook", "echoSong"}))
{
    foreach (var prompt in new[] { PlanCards.GenerationPrompt(game), PlanCards.ReviewPrompt(game),
        PlanCards.PlanningPrompt(game,false), PlanCards.PlanningPrompt(game,true) })
        Assert(prompt.Contains("Italia") && prompt.Contains("età"), "Familiarità culturale e fascia di età");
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

Console.WriteLine("Verifiche carte superate. Importazione, pacchetti, generazione, blocco delle immagini importate e regole delle prove.");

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

static string Pixel(byte shade)
{
    using var file = new MemoryStream();
    file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
    WriteChunk(file, "IHDR"u8, [0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0]);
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
