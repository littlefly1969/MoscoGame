namespace MoscoGame.Core;

public static class PartyCatalog
{
    public static IEnumerable<(Card Card, string Theme, int Difficulty)> TextCards()
    {
        Card Make(string game,string prompt,string answer,string[] items,string explanation) =>
            new() { Id = game + "-" + AnswerMatching.Normalize(answer).Replace(' ', '-'),
                Game=game, Prompt=prompt, Answer=answer, Items=[..items], Explanation=explanation };
        foreach (var (answer, words, explanation) in new (string,string[],string)[]
        {
            ("Bianco",["Neve","Vino","Bandiera","Capelli","Foglio"],"Neve bianca, vino bianco, bandiera bianca, capelli bianchi, foglio bianco."),
            ("Tempo",["Libero","Perso","Pieno","Macchina","Record"],"Tempo libero, tempo perso, tempo pieno, macchina del tempo, tempo record."),
            ("Mano",["Destra","Tesa","Libera","Seconda","Lavare"],"Mano destra, mano tesa, mano libera, di seconda mano, lavare le mani."),
            ("Luna",["Piena","Nuova","Miele","Calante","Mezza"],"Luna piena, luna nuova, luna di miele, luna calante, mezzaluna."),
            ("Fuoco",["Amico","Lento","D'artificio","Sacro","Cessate"],"Fuoco amico, a fuoco lento, fuochi d'artificio, fuoco sacro, cessate il fuoco."),
            ("Acqua",["Dolce","Salata","Ossigenata","Tonica","Potabile"],"Acqua dolce, salata, ossigenata, tonica e potabile."),
            ("Porta",["Blindata","Girevole","Accanto","Chiusa","Ingresso"],"Porta blindata, girevole, della porta accanto, porta chiusa, porta d'ingresso."),
            ("Occhio",["Nudo","Clinico","Bue","Ciclone","Attento"],"A occhio nudo, occhio clinico, occhio di bue, occhio del ciclone, occhio attento."),
            ("Testa",["Coda","Alta","Letto","Corteo","Dura"],"Testa e coda, a testa alta, testa del letto, testa del corteo, testa dura."),
            ("Carta",["Identità","Forno","Regalo","Igienica","Carbone"],"Carta d'identità, da forno, da regalo, igienica e carbone."),
            ("Sole",["Tramonto","Raggi","Eclissi","Occhiali","Levare"],"Tramonto del sole, raggi del sole, eclissi di sole, occhiali da sole, levare del sole."),
            ("Ferro",["Stiro","Battuto","Cavallo","Vecchio","Fil"],"Ferro da stiro, ferro battuto, ferro di cavallo, ferro vecchio, fil di ferro.")
        }) yield return (Make("guillotine",PartyGameRules.GuillotinePrompt,answer,words,explanation),"Parole",2);
        foreach (var subject in new[]{"Aprire un ombrello","Fare la pizza","Remare in canoa","Suonare il violino",
            "Camminare sulla Luna","Lavare un cane","Sciare in discesa","Gonfiare un palloncino","Cercare le chiavi",
            "Piantare un albero","Fare il direttore d'orchestra","Montare una tenda","Fare il fotografo",
            "Pescare con la canna","Preparare un caffè","Cambiare una ruota","Giocare a bowling","Fare il cameriere",
            "Portare una valigia pesante","Sbucciare una banana","Tagliare i capelli","Fare il giocoliere",
            "Guidare un trattore","Fare il bucato"})
            yield return (Make("mime",subject,subject,[],"Mimare senza parole, suoni o oggetti."),"Azioni",1);
        foreach (var (answer, clues, explanation) in new (string,string[],string)[]
        {
            ("Leonardo da Vinci",["Nacqui nel Quattrocento","Mi interessai di anatomia e ingegneria","Lavorai per Ludovico il Moro","Tracciai un uomo inscritto in cerchio e quadrato","Dipinsi la Gioconda"],"Artista e studioso del Rinascimento (1452–1519)."),
            ("Marie Curie",["Nacqui a Varsavia","Studiai a Parigi","Mi occupai di fenomeni radioattivi","Contribuii a isolare il radio","Ricevetti due Nobel in discipline scientifiche diverse"],"Premio Nobel per la fisica 1903 e per la chimica 1911."),
            ("Galileo Galilei",["Nacqui in Toscana nel Cinquecento","Insegnai a Padova","Migliorai strumenti di osservazione","Studiai le lune di Giove","Fui processato per le mie idee astronomiche"],"Fisico e astronomo pisano (1564–1642)."),
            ("Dante Alighieri",["Vissi fra Duecento e Trecento","Fui esiliato dalla mia città","Scrissi anche in latino","Una mia guida letteraria fu Virgilio","Composi la Divina Commedia"],"Poeta fiorentino (1265–1321)."),
            ("Albert Einstein",["Nacqui a Ulm","Lavorai in un ufficio brevetti","Nel 1905 pubblicai lavori fondamentali","Spiegai l'effetto fotoelettrico","Sono celebre per la relatività"],"Nobel per la fisica 1921."),
            ("Frida Kahlo",["Nacqui in Messico","Un incidente segnò la mia vita","Dipinsi numerosi autoritratti","Sposai Diego Rivera","La Casa Azul è un museo dedicato a me"],"Pittrice messicana (1907–1954)."),
            ("Rita Levi-Montalcini",["Nacqui a Torino","Studiai medicina","Lavorai anche negli Stati Uniti","Studiai i fattori di crescita delle cellule nervose","Ricevetti il Nobel nel 1986 con Stanley Cohen"],"Premio Nobel per la fisiologia o medicina."),
            ("Charlie Chaplin",["Nacqui a Londra","Lavorai nel cinema americano","Fui anche regista","Interpretai un vagabondo con bombetta","Diressi e interpretai Il grande dittatore"],"Attore e regista (1889–1977)."),
            ("Ludwig van Beethoven",["Nacqui a Bonn","Mi trasferii a Vienna","Scrissi sonate e sinfonie","Continuai a comporre nonostante la sordità","La mia Nona comprende l'Inno alla gioia"],"Compositore (1770–1827)."),
            ("Nelson Mandela",["Nacqui nel 1918","Studiai legge","Fui incarcerato per molti anni","Ricevetti il Nobel per la pace nel 1993","Divenni presidente del Sudafrica nel 1994"],"Presidente del Sudafrica (1994–1999)."),
            ("Amelia Earhart",["Nacqui negli Stati Uniti","Mi interessai all'aviazione","Attraversai l'Atlantico in solitaria nel 1932","Tentai un giro del mondo in aereo","Scomparvi nel Pacifico nel 1937"],"Aviatrice statunitense."),
            ("Giuseppe Verdi",["Nacqui a Roncole","Mi dedicai al teatro musicale","Una mia opera è Nabucco","Composi Aida","Scrissi anche Rigoletto e La traviata"],"Compositore italiano (1813–1901).")
        })
        {
            var card = Make("person",PartyGameRules.PersonPrompt,answer,clues,explanation);
            card.Variants.Add(answer == "Leonardo da Vinci" ? "Leonardo" : answer.Split(' ')[^1]);
            yield return (card,"Personaggi storici",2);
        }
        foreach(var (prompt, items, explanation) in new (string,string[],string)[]
        {
            ("Ordina dal più antico al più recente.",["Sbarco sulla Luna","Caduta del muro di Berlino","Euro in contanti","Primo iPhone"],"1969, 1989, 2002, 2007."),
            ("Ordina questi pianeti dal più vicino al più lontano dal Sole.",["Mercurio","Venere","Terra","Marte"],"Sono i primi quattro pianeti del Sistema solare."),
            ("Ordina dal minore al maggiore numero di lati.",["Triangolo","Quadrilatero","Pentagono","Esagono"],"3, 4, 5, 6 lati."),
            ("Ordina dal primo all'ultimo mese nell'anno.",["Febbraio","Maggio","Agosto","Novembre"],"2°, 5°, 8°, 11° mese."),
            ("Ordina dal più piccolo al più grande valore in secondi.",["Minuto","Ora","Giorno","Settimana"],"60, 3600, 86400, 604800 secondi."),
            ("Ordina queste fasi della vita umana.",["Neonato","Bambino","Adolescente","Adulto"],"Sequenza delle fasi di crescita."),
            ("Ordina per data di nascita, dal più antico.",["Dante Alighieri","Leonardo da Vinci","Galileo Galilei","Albert Einstein"],"1265, 1452, 1564, 1879."),
            ("Ordina per valore decimale crescente.",["Un quarto","Un terzo","Un mezzo","Tre quarti"],"0,25; circa 0,333; 0,5; 0,75."),
            ("Ordina questi elementi per numero atomico crescente.",["Idrogeno","Elio","Carbonio","Ossigeno"],"Numeri atomici 1, 2, 6 e 8."),
            ("Ordina dalla minore alla maggiore lunghezza.",["Millimetro","Centimetro","Metro","Chilometro"],"0,001 m; 0,01 m; 1 m; 1000 m."),
            ("Ordina queste note dalla più bassa alla più alta nella stessa ottava.",["Do","Re","Fa","Sol"],"Ordine nella scala diatonica ascendente."),
            ("Ordina per data, dalla più antica.",["Unità d'Italia","Prima guerra mondiale (inizio)","Repubblica italiana","Fine della Guerra fredda"],"1861, 1914, 1946, 1991 (dissoluzione URSS).")
        }) yield return (Make("order",prompt,PartyGameRules.OrderAnswer(items),items,explanation),"Ordinamento",2);
    }
    internal static IReadOnlyList<Card> For(string game) => TextCards().Where(x=>x.Card.Game==game).Select(x=>x.Card).ToArray();
}
