namespace MoscoGame.Cards;

public static partial class PlanCards
{
    // Only the writer sees this choice. Keep the rubric and the independent
    // review identical across requested levels, including after a rejection.
    public static string WriterGuidance(string game,int level,EditorialRequest request)
    {
        if(request.PlanCount>0 && game=="guillotine") return "";
        var hard=request.Targets is {} targets ? targets[2]>0 :
            game=="people" ? request.FaceDifficulty>=4 : level==3;
        if(!hard) return "";
        var focus=game switch
        {
            "quiz" => """
                Parti da un argomento familiare e cerca una relazione meno ricordata fra due fatti certi.
                Chiedi un solo fatto, con contesto sufficiente per escludere alternative. Evita la coppia
                più scolastica, le date arbitrarie e le parole che suggeriscono la risposta.
                """,
            "guillotine" => """
                Prova ogni indizio da solo. Se suggerisce subito la soluzione, sostituiscilo con un'altra
                locuzione attestata. Incrocia almeno tre contesti diversi e verifica tutte e cinque le
                espressioni anche contro la migliore soluzione concorrente.
                """,
            "words" => """
                Immagina le prime due spiegazioni spontanee e un sinonimo. Con i cinque divieti chiudi
                queste scorciatoie, comprese categoria e funzione quando rivelatrici. Verifica che resti
                una descrizione concreta e naturale per proprietà, uso o confronto.
                """,
            "order" => """
                Scegli elementi familiari della stessa epoca o dello stesso ordine di grandezza. Almeno
                due confronti devono richiedere conoscenze precise. Verifica i quattro valori distinti,
                stabili e confrontabili con la stessa unità.
                """,
            "person" => """
                Scegli una persona nota attraverso più attività. Intreccia fatti pubblici poco associati
                fra loro. Lascia per ultimo il fatto che scioglie il dubbio fra due candidati plausibili,
                evitando anche lì la citazione o l'opera che regalerebbe il nome.
                """,
            "people" => """
                Seleziona un volto meno esposto del nome, con fotografie reperibili. Per il 4 cerca
                una figura riconoscibile da chi segue il settore, per il 5 una figura di rilievo nota
                visivamente soprattutto agli appassionati. Verifica la notorietà del viso a parte dagli indizi.
                """,
            "mime" => """
                Scegli un'azione concreta con una breve sequenza di gesti sicuri e semplici da eseguire.
                Ciascun gesto può avere più significati, ma solo una soluzione naturale li spiega insieme.
                """,
            "draw" => """
                Scegli un soggetto che si possa tracciare in pochi segni. La soluzione deve dipendere
                dalla relazione fra due elementi disegnabili, senza una sagoma iconica che basti da sola.
                """,
            "sketch" => """
                Scegli un soggetto concreto il cui profilo sia comune a più oggetti. Progetta prima due
                dettagli distintivi che insieme lo rendano univoco. Traccia prima le parti condivise,
                poi i rapporti fra le parti e nell'ultimo terzo il dettaglio decisivo. Verifica che la
                sagoma iniziale non basti e che il disegno finito sia nitido e identificabile. Niente
                tratti di riempimento, particolari minuscoli o ritardi ottenuti ripassando le stesse linee.
                """,
            "lips" => """
                Forma una frase quotidiana di cinque o sei parole con finale poco prevedibile e movimenti
                labiali simili in due passaggi. Mantieni punti di appoggio visibili e una lettura univoca.
                """,
            "discover" => """
                Costruisci una frase naturale con due parole chiave poco prevedibili l'una dall'altra.
                Dai un indizio indiretto che le colleghi e verifica che le lettere rivelate possano
                restringere davvero le alternative. Evita proverbi completabili a memoria.
                """,
            "songbook" => """
                Scegli un brano riconoscibile dell'epoca richiesta il cui titolo non venga subito in
                mente. Evita il maggior successo dell'artista. Incrocia indizi verificabili su uscita
                e contesto, senza parole del titolo o versi del testo.
                """,
            _ => throw Invalid()
        };
        var retry=request.Attempt switch
        {
            0 => "Confronta mentalmente almeno tre proposte per ogni posto difficile.",
            1 => "Riparti da un altro contesto compatibile. Elimina la prima associazione spontanea e confronta tre alternative.",
            _ => """
                Parti da due risposte plausibili e individua ciò che le distingue. Costruisci la prova
                attorno a quella differenza, poi elimina l'alternativa con un elemento preciso e verificabile.
                """
        };
        return $"""
            Solo per i posti difficili (fascia 3, oppure volti 4–5), applica questo controllo prima di scrivere.
            {retry}
            {focus}
            Scarta sia le prove risolvibili a colpo d'occhio sia quelle arbitrarie o oscure. Rispetta
            sempre tema, pubblico, eventuali soggetti assegnati e quantità richieste per ogni fascia.
            Restituisci solo il formato previsto, senza alternative o spiegazioni aggiuntive.
            """;
    }
}
