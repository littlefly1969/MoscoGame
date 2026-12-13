namespace MoscoGame.Cards;

internal static class StarterDeck
{
    // Each group contains cards from the same theme at the same editorial difficulty.
    internal static readonly (string Theme, int Difficulty, string Rows)[] Taboo =
    [
        ("Casa", 1, """
            Ombrello|pioggia|bagnarsi|aprire|manico|temporale
            Frigorifero|freddo|cucina|cibo|porta|congelatore
            Cuscino|letto|testa|dormire|morbido|federa
            Zerbino|piedi|porta|pulire|ingresso|tappeto
            Lampadina|luce|accendere|elettricità|lampada|filamento
            """),
        ("Cucina", 1, """
            Padella|friggere|manico|fuoco|olio|pentola
            Grembiule|cucinare|indossare|macchia|cuoco|tasca
            Frullato|frutta|mixer|latte|bere|bicchiere
            Grissino|pane|lungo|croccante|farina|torinese
            Tovagliolo|tavola|bocca|carta|stoffa|piegare
            """),
        ("Natura", 1, """
            Chiocciola|guscio|lenta|lumaca|antenne|bava
            Vulcano|lava|eruzione|montagna|cratere|Etna
            Cascata|acqua|cadere|fiume|salto|roccia
            Riccio|aculei|animale|palla|bosco|pungere
            Pigna|pino|albero|semi|bosco|strobilo
            """),
        ("Trasporti", 1, """
            Bicicletta|pedali|ruote|sellino|catena|manubrio
            Traghetto|nave|mare|auto|porto|isola
            Mongolfiera|pallone|aria|volare|cesto|bruciatore
            Tram|binari|città|fermata|biglietto|elettrico
            Carriola|ruota|giardino|terra|manici|trasportare
            """),
        ("Oggetti", 2, """
            Clessidra|sabbia|tempo|vetro|minuti|capovolgere
            Bussola|nord|ago|direzione|magnete|orientamento
            Imbuto|versare|bottiglia|liquido|cono|travasare
            Graffetta|fogli|metallo|ufficio|fermare|mollette
            Binocolo|vedere|lontano|lenti|occhi|ingrandire
            """),
        ("Città", 2, """
            Rotatoria|rotonda|traffico|macchine|incrocio|precedenza
            Marciapiede|pedoni|strada|camminare|bordo|asfalto
            Sottopassaggio|sotto|scala|treno|attraversare|tunnel
            Citofono|suonare|campanello|portone|parlare|condominio
            Pensilina|fermata|autobus|copertura|attesa|pioggia
            """),
        ("Tempo libero", 2, """
            Aquilone|vento|filo|volare|carta|coda
            Segnalibro|pagina|libro|leggere|segno|ritrovare
            Amaca|sdraiarsi|rete|alberi|dondolare|relax
            Origami|carta|piegare|Giappone|gru|foglio
            Caleidoscopio|specchi|colori|tubo|ruotare|forme
            """),
        ("Fenomeni", 2, """
            Eco|voce|ripetere|montagna|suono|risposta
            Brina|ghiaccio|freddo|mattina|erba|bianco
            Miraggio|deserto|illusione|acqua|calore|vedere
            Risacca|mare|onde|spiaggia|ritorno|rumore
            Rugiada|gocce|notte|erba|umidità|mattina
            """),
        ("Idee", 3, """
            Nostalgia|ricordo|passato|mancanza|infanzia|rimpianto
            Paradosso|contraddizione|logica|assurdo|apparenza|impossibile
            Equilibrio|stabilità|bilancia|cadere|peso|simmetria
            Indizio|prova|mistero|detective|traccia|soluzione
            Imprevisto|programma|sorpresa|piano|inatteso|cambiare
            """),
        ("Lavori", 3, """
            Restauratore|antico|opera|riparare|quadro|conservare
            Cartografo|mappa|geografia|disegnare|territorio|scala
            Falegname|legno|mobile|sega|martello|bottega
            Apicoltore|api|miele|alveare|arnia|puntura
            Liutaio|violino|strumento|corde|legno|musica
            """),
    ];

    internal static readonly (string Theme, int Difficulty, string Rows)[] Drawings =
    [
        ("Casa", 1, """
            Una tazza fumante|tazza calda;tazza di bevanda calda|Recipiente con manico e linee di vapore che salgono
            Un gatto sul tappeto|gatto sdraiato sul tappeto|Sagoma felina sopra una superficie piatta con bordi
            Un calzino bucato|calza strappata;bucato al calzino|Calzino sagomato con un foro disegnato nel tessuto
            Un orologio a cucù|orologio col cuculo;orologio a cuculo|Quadrante affiancato da uno sportello con un uccellino
            Un vasetto rovesciato|vaso capovolto;vasetto a testa in giù|Piccolo contenitore inclinato con materiale che ne esce
            """),
        ("Cucina", 1, """
            Un uovo al tegamino|uovo all'occhio di bue;uovo fritto|Cerchio del tuorlo al centro di un contorno irregolare nella padella
            Una fetta di anguria|fetta di cocomero|Spicchio con buccia curva e semi nella polpa
            Una torta con tre candeline|torta con 3 candeline|Torta sormontata da tre candele distinte
            Un cono con due palline di gelato|gelato a due gusti;cono con due palline|Cono e due palline ben visibili sopra il bordo
            Un colino pieno di spaghetti|scolapasta con spaghetti|Contenitore forato o con manici da cui sporgono fili di pasta
            """),
        ("Natura", 1, """
            Una lumaca su una foglia|chiocciola sulla foglia|Animale a spirale con antenne sopra una forma fogliare
            Una coccinella su un fiore|coccinella sul fiore|Insetto a dorso puntinato appoggiato sui petali
            Un cactus con un fiore|cactus fiorito|Pianta spinosa con un fiore riconoscibile
            Un nido con due uova|nido con 2 uova|Coppa di rametti che contiene due uova
            Una montagna innevata|montagna con la neve|Cima con un confine visibile tra la neve e il pendio
            """),
        ("Movimento", 1, """
            Un salto con la corda|saltare la corda|Persona sollevata con un arco di corda collegato a entrambe le mani
            Una barca a remi|barca con remi|Scafo con almeno un remo sporgente
            Un autobus con il bagagliaio aperto|pullman con vano bagagli aperto|Veicolo lungo con finestre e vano aperto al di sotto
            Un monopattino accanto a una panchina|monopattino vicino alla panchina|Mezzo con pedana e manubrio insieme a un sedile da parco
            Un aeroplano sopra le nuvole|aereo sulle nuvole|Aereo e nuvole disegnate al di sotto
            """),
        ("Oggetti", 2, """
            Un binocolo puntato verso la luna|guardare la luna col binocolo|Tubi affiancati orientati verso una luna riconoscibile
            Una chiave spezzata nella serratura|chiave rotta nella toppa|Parti della chiave separate con un frammento nella toppa
            Un gomitolo inseguito da un gatto|gatto che rincorre un gomitolo|Filato circolare con filo libero e felino in movimento verso di lui
            Un salvadanaio a forma di maiale|maialino salvadanaio|Silhouette suina con fessura o moneta
            Un timbro accanto a un'impronta|timbro e impronta timbrata|Impugnatura del timbro e segno corrispondente su una superficie
            """),
        ("Città", 2, """
            Una fontana a due vasche|fontana a 2 vasche|Due bacini distinguibili collegati da un getto
            Una folla sotto un solo ombrello|gruppo di persone sotto un ombrello|Più figure riparate da una singola copertura a cupola
            Un furgone bloccato sotto un ponte|furgone incastrato sotto un ponte|Mezzo alto a contatto con l'arcata o la trave del ponte
            Un ponte levatoio alzato|ponte mobile sollevato|Passerella ruotata o sollevata sopra un corso d'acqua o un fossato
            Una bicicletta legata a un lampione|bici legata al lampione|Bicicletta e palo d'illuminazione uniti da catena o lucchetto
            """),
        ("Mestieri", 2, """
            Un ciabattino che ripara una scarpa|calzolaio che aggiusta una scarpa|Persona che lavora su una scarpa con attrezzi visibili
            Un apicoltore che ispeziona un favo|apicoltore con favo|Persona con maschera da apicoltore accanto a celle esagonali o a un'arnia
            Un barbiere che regola la barba|barbiere che taglia la barba|Persona con strumento vicino al mento di un'altra
            Un ceramista al tornio|vasaio al tornio|Persona con le mani attorno a un recipiente su un disco
            Un giardiniere che pota una siepe|giardiniere che taglia la siepe|Persona con cesoie su una fila di arbusti
            """),
        ("Giochi", 2, """
            Un aquilone impigliato su un ramo|aquilone incastrato in un albero|Sagoma dell'aquilone e filo a contatto con un ramo
            Una torre di carte che cade|castello di carte che crolla|Carte disposte a triangolo, con almeno una parte in caduta
            Una pedina fuori da una scacchiera|pezzo degli scacchi fuori dalla scacchiera|Griglia a colori alternati e pezzo situato esternamente
            Una biglia sulla cima di una rampa|biglia in cima al pendio|Sfera alla parte alta di una superficie inclinata
            Una costruzione con un pezzo sbagliato|torre con un blocco fuori misura|Visibile incongruenza fra un blocco e il suo alloggiamento
            """),
        ("Azioni", 3, """
            Cercare gli occhiali che si hanno in testa|cercare gli occhiali sulla testa|Montatura sulla sommità del capo e gesto di ricerca altrove
            Inseguire la propria ombra|rincorrere la propria ombra|Figura in movimento verso la sagoma proiettata dal suo corpo
            Passarsi un biglietto di nascosto|scambiarsi una nota di nascosto|Due persone si passano un foglietto al riparo dallo sguardo di una terza
            Scambiare la propria valigia con quella di uno sconosciuto|prendere la valigia sbagliata;scambio di valigie|Due viaggiatori con bagagli simili e indizi visivi dello scambio
            Tenere insieme uno scatolone che si apre|chiudere uno scatolone mentre si apre|Figura che tenta di trattenere i lembi mentre qualcosa fuoriesce
            """),
        ("Espressioni", 3, """
            Avere la testa fra le nuvole|avere la testa tra le nuvole;testa fra le nuvole|Testa circondata da nuvole o figura distratta con lo sguardo in alto
            Fare un buco nell'acqua|buco nell'acqua|Tentativo rappresentato come foro o colpo che viene richiuso dall'acqua
            Mettere il carro davanti ai buoi|carro davanti ai buoi|Carro posto prima degli animali rispetto al verso di marcia
            Prendere due piccioni con una fava|due piccioni con una fava|Una singola fava attirante due uccelli distinguibili
            Cercare un ago in un pagliaio|ago nel pagliaio|Piccolo ago associato a una ricerca dentro una massa di paglia
            """),
    ];

    internal static readonly (string Theme, int Difficulty, string Rows)[] Questions =
    [
        ("Geometria", 1, """
            Quanti lati ha un pentagono?|Cinque|5|Il prefisso penta indica cinque e un pentagono ha cinque lati
            Quale figura piana ha tre lati?|Triangolo|un triangolo|Il nome triangolo indica tre angoli e la figura ha anche tre lati
            Quanti vertici ha un rettangolo?|Quattro|4|Si contano i quattro punti in cui si incontrano coppie di lati
            Quale solido ha sei facce tutte quadrate e congruenti?|Cubo|un cubo|Nel cubo tutte le sei facce sono quadrati uguali
            Come si chiama il segmento dal centro di un cerchio a un punto della circonferenza?|Raggio|il raggio|Un raggio unisce il centro a un punto della circonferenza
            """),
        ("Calcolo", 1, """
            Su un tavolo ci sono 8 matite e ne togli 3. Quante ne rimangono sul tavolo?|Cinque|5;cinque matite|Otto meno tre fa cinque
            In 4 scatole ci sono 6 bottoni ciascuna. Quanti bottoni ci sono in tutto?|Ventiquattro|24;ventiquattro bottoni|Quattro gruppi da sei contengono ventiquattro bottoni
            Qual è la metà di trenta?|Quindici|15|Trenta diviso per due fa quindici
            Quanto fa 9 più 7?|Sedici|16|Nove più uno fa dieci e restano sei da sommare
            Tre amici si dividono 18 gettoni in parti uguali. Quanti gettoni riceve ciascuno?|Sei|6;sei gettoni|Diciotto diviso per tre fa sei
            """),
        ("Parole", 1, """
            Quante lettere ha la parola «bosco»?|Cinque|5|Le lettere sono b, o, s, c, o
            Qual è il plurale di «fiore»?|Fiori|i fiori|Il plurale di fiore termina in i
            Quale lettera apre e chiude la parola «radar»?|Erre|r;la r|La prima e l'ultima lettera sono entrambe r
            Nella parola «finestra», quale lettera viene immediatamente dopo la n?|E|la e|Le prime quattro lettere sono f, i, n, e
            Quanti verbi contiene la frase «La barca oscilla mentre piove»?|Due|2|Oscilla e piove sono entrambi verbi
            """),
        ("Tempo", 1, """
            Quanti minuti ci sono in un'ora e mezza?|Novanta|90;90 minuti;novanta minuti|Sessanta minuti più trenta fanno novanta
            Che giorno segue immediatamente il giovedì?|Venerdì|il venerdì|Nella successione settimanale venerdì viene dopo giovedì
            Quale mese viene subito prima di novembre?|Ottobre|-|Ottobre è il decimo mese e novembre è l'undicesimo
            Quale ora sarà un'ora dopo le 23:30, usando il formato a 24 ore?|00:30|0:30;mezzanotte e mezza;zero e trenta|Dopo mezzanotte il conteggio riparte da zero
            Quanto tempo passa dalle 15:10 alle 15:40 dello stesso giorno?|Trenta minuti|30;30 minuti;mezz'ora|Si sottraggono dieci minuti da quaranta
            """),
        ("Logica", 2, """
            Ada è più alta di Bea, e Bea è più alta di Ciro. Chi è la persona più bassa?|Ciro|-|Ciro è più basso di Bea, che a sua volta è più bassa di Ada
            In un sacchetto ci sono soltanto 3 biglie rosse e 2 verdi. Qual è il minimo numero da estrarre senza guardare per avere sicuramente due biglie dello stesso colore?|Tre|3;tre biglie|Le prime due potrebbero essere di colori diversi. La terza ripete uno dei due colori
            Quanti numeri pari ci sono fra 1 e 10, includendo gli estremi?|Cinque|5|Sono 2, 4, 6, 8 e 10
            Una fila ha 9 persone. Quale posizione ha la persona esattamente al centro, contando dalla prima?|Quinta|5;5ª;quinta posizione|Restano quattro persone davanti e quattro dietro
            Hai numerato 6 caselle di fila da 1 a 6. Quali due caselle hanno uguale distanza dalle estremità e sono adiacenti fra loro?|3 e 4|tre e quattro;quattro e tre;4 e 3|Le due caselle centrali sono la terza e la quarta
            """),
        ("Misure", 2, """
            Quanti millimetri ci sono in tre centimetri?|Trenta|30;trenta millimetri;30 millimetri|Si moltiplicano i centimetri per dieci
            Quanti grammi sono due chilogrammi e mezzo?|Duemilacinquecento|2500;2.500;2500 grammi;duemilacinquecento grammi|Un chilogrammo vale mille grammi e mezzo chilogrammo ne vale cinquecento
            Quanti centilitri sono mezzo litro?|Cinquanta|50;50 cl;cinquanta centilitri|Un litro vale cento centilitri
            Un tavolo è largo 80 cm e lungo 120 cm. Qual è il suo perimetro, espresso in metri?|Quattro metri|4;quattro;4 m;4 metri|Due volte ottanta più due volte centoventi fanno quattrocento centimetri
            Una brocca contiene 1,5 litri. Ne versi 300 millilitri. Quanti millilitri restano?|Milleduecento|1200;1.200;1200 ml;milleduecento millilitri|Millecinquecento meno trecento fa milleduecento
            """),
        ("Calcolo", 2, """
            Quale numero intero elevato al quadrato dà 49 ed è positivo?|Sette|7|Sette per sette fa quarantanove
            Qual è il 25 percento di ottanta?|Venti|20|Venticinque percento è un quarto e un quarto di ottanta vale venti
            A quanto ammonta uno sconto di un quinto su 45 euro?|Nove euro|9;9 euro;nove|Quarantacinque diviso per cinque fa nove
            Qual è la somma di tre numeri consecutivi a partire da 12 incluso?|Trentanove|39|Dodici più tredici più quattordici fa trentanove
            Una canzone dura 2 minuti e 25 secondi. Quanti secondi dura?|Centoquarantacinque|145;145 secondi;centoquarantacinque secondi|Due minuti sono centoventi secondi, a cui si aggiungono venticinque
            """),
        ("Parole", 2, """
            In «meno male», quale lettera compare esattamente tre volte?|Nessuna|-|M ed e compaiono due volte, tutte le altre una sola volta
            Se togli la prima lettera alla parola «spalla», quale parola rimane?|Palla|una palla|Rimuovendo la s iniziale resta palla
            Tra «tenda», «torta» e «tinta», quale parola contiene una vocale diversa dalla a che compare due volte?|Nessuna|-|La e di tenda, la o di torta e la i di tinta compaiono tutte una volta sola
            Quale lettera compare sia in «quadro» sia in «plinto», come ultima lettera di entrambe?|O|la o|Entrambe finiscono con la lettera o
            Quali sono le due consonanti che compaiono una volta in ciascuna delle parole «mare», «remo» e «ramo»?|Emme ed erre|m e r;r e m;emme e erre;erre e emme;emme e r;erre e m|Le due consonanti sono m e r in tutte e tre le parole
            """),
        ("Logica", 3, """
            In un cassetto ci sono 4 calzini blu e 3 grigi. Quanti ne devi prendere come minimo al buio per avere sicuramente due calzini blu?|Cinque|5;cinque calzini|Nel caso peggiore i primi tre sono tutti grigi, poi servono due blu
            Un codice ha tre cifre diverse. La prima è 2, la seconda è il doppio della prima e la somma delle tre è 11. Qual è il codice?|245|due quattro cinque|La seconda cifra è 4 e la terza vale 11 meno 6, cioè 5
            Una scatola chiusa contiene almeno un oggetto, e ogni oggetto nella scatola è un gettone rosso oppure blu. Nessuno è rosso. Di che colore è ciascun gettone?|Blu|blu tutti;tutti blu|Delle due possibilità per ogni gettone resta soltanto il blu
            Quante coppie diverse si possono formare con quattro persone, prescindendo dall'ordine nella coppia?|Sei|6;sei coppie|Quattro persone hanno tre possibili compagni ciascuna, ma ogni coppia si conterebbe due volte
            Un gioco assegna 2 punti per risposta corretta e ne toglie 1 per risposta errata. Dopo 5 risposte il punteggio è 4. Quante risposte erano corrette?|Tre|3;tre risposte|Tre corrette valgono sei punti e due errori ne sottraggono due
            """),
        ("Geometria", 3, """
            Un quadrato ha area 49 centimetri quadrati. Quanto misura il suo perimetro in centimetri?|Ventotto|28;28 centimetri;ventotto centimetri|Il lato misura sette centimetri, quindi il perimetro è quattro volte sette
            Un triangolo ha due angoli interni di 35 e 65 gradi. Quanto misura il terzo angolo?|Ottanta gradi|80;80 gradi;ottanta|Gli angoli interni di un triangolo piano sommano a centottanta gradi
            Quante diagonali ha un pentagono convesso?|Cinque|5;5 diagonali;cinque diagonali|Da ciascun vertice partono due diagonali e ogni diagonale ha due estremi
            Un rettangolo di carta ha lati di 4 e 9 centimetri. Raddoppi solo il lato da 4. Qual è la nuova area?|Settantadue centimetri quadrati|72;settantadue;72 cm²;72 centimetri quadrati|I nuovi lati sono 8 e 9 centimetri, che moltiplicati danno 72
            Un cubo viene tagliato in otto cubetti uguali. Se il lato del cubo iniziale è 6 centimetri, quanto misura il lato di ciascun cubetto?|Tre centimetri|3;tre;3 centimetri;3 cm|I cubetti formano una griglia di due per lato, quindi ciascun lato è la metà di sei
            """),
    ];
}
