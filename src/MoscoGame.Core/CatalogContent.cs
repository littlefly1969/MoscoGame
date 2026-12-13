namespace MoscoGame.Core;

internal static class CatalogContent
{
    internal static readonly (string Prompt, string Answer, string[] Variants)[] Quiz =
    [
        ("Quanti lati ha un esagono?", "Sei", ["6"]),
        ("Quale pianeta chiamiamo il pianeta rosso?", "Marte", []),
        ("Qual è la capitale del Portogallo?", "Lisbona", ["Lisboa"]),
        ("Quale strumento misura la temperatura?", "Termometro", ["Il termometro"]),
        ("Quanti minuti ci sono in due ore e mezza?", "Centocinquanta", ["150"]),
        ("Quale metallo ha come simbolo chimico Fe?", "Ferro", ["Il ferro"]),
        ("Quale continente ospita il deserto del Sahara?", "Africa", ["L'Africa"]),
        ("Qual è il primo mese che ha esattamente trenta giorni?", "Aprile", []),
        ("Come si chiama il risultato di una moltiplicazione?", "Prodotto", ["Il prodotto"]),
        ("Qual è il nome italiano del fiume che attraversa Parigi?", "Senna", ["La Senna", "Seine"]),
        ("Quanti anni attraversa un lustro?", "Cinque", ["5"]),
        ("Quale gas rappresenta la maggior parte dell'atmosfera terrestre?", "Azoto", ["L'azoto", "Nitrogeno", "N2"]),
        ("In quale sport si cerca di mandare un volano oltre una rete?", "Badminton", []),
        ("Quale nota musicale è indicata dalla lettera A nella notazione anglosassone?", "La", []),
        ("Come si chiama un poligono con otto lati?", "Ottagono", ["Un ottagono"]),
        ("In quale oceano si trovano le isole Hawaii?", "Pacifico", ["Oceano Pacifico"]),
    ];

    internal static readonly (string Answer, string[] Forbidden)[] Words =
    [
        ("Soffitta", ["Tetto", "Scala", "Casa", "Polvere", "Ultimo piano"]),
        ("Lanterna", ["Luce", "Candela", "Vetro", "Notte", "Manico"]),
        ("Bussola", ["Nord", "Ago", "Orientamento", "Mappa", "Magnete"]),
        ("Ombrellone", ["Spiaggia", "Sole", "Ombra", "Aprire", "Ombrello"]),
        ("Clessidra", ["Sabbia", "Tempo", "Vetro", "Girare", "Minuti"]),
        ("Crostata", ["Dolce", "Marmellata", "Frolla", "Forno", "Torta"]),
        ("Marciapiede", ["Strada", "Pedone", "Camminare", "Bordo", "Traffico"]),
        ("Castagna", ["Riccio", "Autunno", "Bosco", "Marrone", "Arrostire"]),
        ("Tapparella", ["Finestra", "Avvolgere", "Sole", "Cinghia", "Buio"]),
        ("Telescopio", ["Stelle", "Lente", "Cielo", "Astronomia", "Lontano"]),
        ("Gocciolina", ["Acqua", "Pioggia", "Piccola", "Cadere", "Liquido"]),
        ("Stampella", ["Camminare", "Braccio", "Gamba", "Infortunio", "Appoggio"]),
        ("Guinzaglio", ["Cane", "Collare", "Passeggiata", "Corda", "Tirare"]),
        ("Barattolo", ["Vetro", "Coperchio", "Conserva", "Contenitore", "Aprire"]),
        ("Segnalibro", ["Libro", "Pagina", "Carta", "Lettura", "Segnare"]),
        ("Tovaglia", ["Tavola", "Tessuto", "Pranzo", "Piatti", "Macchia"]),
        ("Schiaccianoci", ["Noce", "Guscio", "Rompere", "Pinza", "Frutta secca"]),
        ("Timbro", ["Inchiostro", "Carta", "Ufficio", "Premere", "Bolletto"]),
        ("Ringhiera", ["Balcone", "Scala", "Metallo", "Cadere", "Protezione"]),
        ("Portachiavi", ["Chiave", "Anello", "Tasca", "Porta", "Metallo"]),
        ("Lavagna", ["Gesso", "Scuola", "Scrivere", "Nero", "Cancellare"]),
        ("Stivaletto", ["Scarpa", "Caviglia", "Tacco", "Piede", "Cuoio"]),
        ("Fisarmonica", ["Strumento", "Soffietto", "Tasti", "Musica", "Suonare"]),
        ("Cavatappi", ["Bottiglia", "Vino", "Tappo", "Spirale", "Aprire"]),
    ];

    internal static readonly string[] Drawings =
    [
        "Un annaffiatoio che dà acqua a un cactus",
        "Un robot che salta una pozzanghera",
        "Un polpo che suona il tamburo",
        "Una bicicletta con un cestino di mele",
        "Un razzo che trasporta una torta",
        "Una tartaruga con gli occhiali da sole",
        "Due pinguini che giocano a pallavolo",
        "Una civetta su un faro",
        "Un treno che attraversa un arcobaleno",
        "Un gatto che dorme su un pianoforte",
        "Un orso che legge una mappa",
        "Una formica con un ombrello",
        "Un coccodrillo che fotografa un fiore",
        "Un aquilone impigliato in un castagno",
        "Un riccio che indossa un casco",
        "Un alpaca che fa volare un aeroplanino di carta",
    ];
}
