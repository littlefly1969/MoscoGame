# Indovina cosa disegno

Tutte le squadre guardano la matita sullo schermo e si prenotano per rispondere. **Disegno** rimane la prova distinta in cui una persona disegna sul telefono.

## Preparare la prima partita

1. Aggiorna insieme API, interfaccia e servizio ChatGPT. Se usi il connettore sul PC, aggiornalo e lascialo acceso durante la preparazione. Il server crea automaticamente le tabelle al primo avvio. L’archivio iniziale è vuoto.
2. Collega il piano da **Regia → Carte e archivi → Configurazione AI**. Apri **Generazione → Indovina cosa disegno → Nuovo lotto di disegni**. Prova anzitutto con due carte.
3. Imposta da 1 a 1.000 disegni, tema, pubblico, stile e colori. Scegli un livello o le percentuali di difficoltà **Mista**. Se hai il permesso di pubblicare, scegli **Tutte le regie** solo per i disegni da condividere dopo l’approvazione.
4. Premi **Aggiungi alla coda**. Segui il lavoro in **Coda di generazione**. Dopo tre tentativi consecutivi senza risultati il lotto diventa **Parziale** e il server prosegue con il successivo. Se lo scarto dipende dal livello o da una quota già completa, la generazione diretta può arrivare a cinque tentativi consecutivi. **Riprendi lotto** richiede i disegni mancanti. Con **Ferma e conserva le carte** mantieni le bozze e annulli i ridisegni pendenti.
5. In **Revisione** filtra per **Lotto** e **Da approvare**. L’elenco mostra subito soggetto e categoria. Seleziona un disegno per vedere la figura intera. Premi **Riproduci** e usa il cursore per controllare l’ordine degli indizi. Correggi la soluzione, inserisci fino a otto sinonimi separati da punto e virgola e controlla tema, pubblico e difficoltà. **Approva carta** salva le modifiche e rende disponibile quel disegno.
6. In regia manuale scegli **Indovina cosa disegno** fra le sfide al pulsante. Nel tabellone automatico attiva la prova, scegli il peso e la durata. Sono disponibili filtri per archivio, tema, pubblico e difficoltà. La regia mostra la disponibilità complessiva. All’avvio il server esclude i soggetti già usati nella stessa partita.

## Approvazione e controllo dei disegni

Puoi approvare i disegni idonei già pronti con [Approva tutte](../README.md#approvazione-rapida). Al termine dell’intera coda puoi anche scegliere l’[approvazione manuale, automatica o selettiva](../README.md#approvazione-a-fine-coda). I disegni modificati in bozza, ritirati, rigenerati o appartenenti a lotti fermati richiedono un controllo individuale. Puoi usare **Mostra tutte le bozze** per rimuovere i filtri di lotto e ricerca.

Durante la generazione il connettore verifica i tratti e comunica al revisore l’eventuale regola violata e il numero del tratto. Nella revisione ordinaria il modello può correggere il disegno. Connettore e server ricontrollano il risultato. Se il controllo fallisce, leggi il motivo accanto al lotto.

Con **Fai riconoscere il disegno al modello durante il controllo AI** il connettore invia al revisore un PNG ricavato dai tratti e le indicazioni sul pubblico, senza suggerire la soluzione. Nei lotti con il connettore aggiornato un solo PNG mostra il disegno a un terzo del tempo, a due terzi e alla fine. Il modello prova a riconoscere il soggetto e valuta quando gli indizi permettono di distinguerlo da alternative plausibili. Una risposta «Incerto» fa scartare la proposta. Confronta la risposta con la figura nell’archivio. Se il modello non accetta immagini, prepara i disegni mancanti in un nuovo lotto con la revisione ordinaria.

Il valore della revisione è indicativo. La verifica visiva del modello e l’approvazione del lotto sono due scelte indipendenti. **Salva in bozza** e **Ritira** escludono una carta dalle estrazioni successive. **Rigenera** richiede allo stesso piano una nuova versione del soggetto salvato e riporta la carta in bozza. In caso di errore puoi ancora esaminare la versione precedente. **Elimina** rimuove la carta dall’archivio. I turni già iniziati mantengono la copia della carta in uso.

## Regole e tempi

- Durata da 10 a 180 secondi. La matita completa il disegno nel primo 90% del tempo e lascia la figura intera sullo schermo nel tempo restante.
- Quando una squadra si prenota dal telefono ufficiale o dal pulsante associato, il disegno si ferma. Il telefono ufficiale invia la risposta scritta. Il server confronta la risposta con la soluzione e i sinonimi ammessi.
- Una risposta corretta assegna subito 3 punti alla squadra di turno o 2 a un’altra squadra. Dopo un errore valgono le penalità e le regole di riammissione scelte in regia. In caso di errore o tempo di risposta scaduto, dopo 1,5 secondi la matita riparte automaticamente dal punto salvato.
- Nel tabellone serve l’OK di tutti i telefoni ufficiali prima del conto alla rovescia. Se un telefono è fuori uso, dopo almeno un OK la regia può confermare un avvio di emergenza che viene registrato in cronologia. Se le carte disponibili sono insufficienti, amplia i filtri o approva altre carte. Se una carta viene ritirata durante l’attesa, il server verifica di nuovo l’archivio al via. Se la prova si blocca, aggiungi carte compatibili e usa il comando per riprovare.

## Dati e riproduzione

Il server salva primitive numeriche su una superficie 800 × 480. Sono ammessi solo segmenti, ellissi e curve cubiche con coordinate delimitate, da 4 a 64 tratti e sette colori. Nessun filmato, SVG esterno o codice del modello viene eseguito. La TV e i telefoni ricevono il tratto corrente con un anticipo massimo di circa 400 millisecondi per la riproduzione fluida fra aggiornamenti. Durante la prenotazione il server invia la porzione ferma. La soluzione e le varianti compaiono solo a turno concluso. Il commento di revisione rimane nell’archivio.

Il gioco usa il collegamento al server MoscoGame. Dopo l’approvazione delle carte la prova può funzionare anche con ChatGPT scollegato.
