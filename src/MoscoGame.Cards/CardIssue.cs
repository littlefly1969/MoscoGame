namespace MoscoGame.Cards;

// Only rule identifiers travel between the connector and the API. Never echo
// JSON keys, solutions or exception messages from an untrusted reply.
public sealed record CardIssue(string Rule)
{
    private string? Detail => Rule switch
    {
        "json" => "serve un oggetto JSON leggibile, senza campi ripetuti",
        "game" => "il campo game manca o indica un’altra prova",
        "fields" => "la carta contiene campi non previsti dalla prova",
        "language" => "il campo language deve indicare it",
        "text" => "testo non valido, rimuovi link, markup e caratteri di controllo",
        "prompt" => "testo della carta assente o non valido (massimo 500 caratteri)",
        "answer" => "risposta assente o non valida (massimo 160 caratteri)",
        "explanation" => "spiegazione assente o non valida (massimo 1000 caratteri)",
        "variants" => "servono al massimo 12 varianti testuali non vuote di massimo 160 caratteri",
        "forbidden" => "le parole vietate devono essere un elenco vuoto per questa prova",
        "items" => "gli elementi devono essere testi distinti e non vuoti entro i limiti della prova",
        "subject" => "testo e risposta devono indicare lo stesso soggetto",
        "reveal" => "la domanda o un indizio rivela la soluzione o una variante",
        "lips" => "lascia prompt vuoto e usa una frase di 1–6 parole entro 48 caratteri",
        "discover" => "usa un indizio entro 60 caratteri senza svelare la frase, 3–9 parole di massimo 12 caratteri, 55 in tutto, senza varianti",
        "guillotine" => "servono cinque indizi distinti di una sola parola entro 40 caratteri",
        "person" => "servono cinque indizi distinti entro 240 caratteri",
        "order" => "servono quattro elementi distinti entro 32 caratteri, senza varianti, e la risposta nello stesso ordine separata da →",
        "criterion" => "il criterio di ordinamento elenca già tutti gli elementi",
        "music" => "choiceId deve indicare un brano dell’elenco autorizzato",
        "echoSong" => "servono solo titolo e interprete validi entro 100 caratteri ciascuno",
        "songFormat" => "Formato della scheda canzone non valido",
        "songMetadata" => "titolo, interprete, genere, anno o difficoltà del brano non validi",
        "songCount" => "servono cinque indizi e da una a tre curiosità",
        "songText" => "indizi e curiosità devono essere distinti, entro 240 caratteri e senza riferimenti ad Amazon",
        "songReveal" => "un indizio rivela il titolo o l’interprete",
        "songDifficulty" => "Difficoltà della canzone diversa da quella richiesta",
        "songDuplicate" => "brano già presente tra le esclusioni",
        "songDecade" => "anno del brano fuori dal decennio richiesto",
        _ => null
    };

    public bool IsValid() => Detail != null;
    public string Describe() => Detail ?? "carta non valida";
}

public sealed class CardRuleException(string rule) : InvalidOperationException(new CardIssue(rule).Describe())
{
    public CardIssue Issue { get; } = new(rule);
}
