# Indovina cosa disegno

Tutte le squadre guardano la matita sullo schermo e si prenotano per rispondere. **Disegno** rimane la prova distinta in cui una persona disegna sul telefono.

## Preparare la prima partita

1. Aggiorna insieme API, interfaccia e servizio ChatGPT. Se usi il connettore sul PC, aggiornalo e lascialo acceso durante la preparazione. Il server crea automaticamente le tabelle al primo avvio. L’archivio iniziale è vuoto.
2. Collega il piano da **Regia → Le mie risorse → ChatGPT personale**. Apri **Archivio disegni AI → Nuovo lotto di disegni**. Prova anzitutto con due carte. Se il piano collegato sul server elenca GPT-6.3 Astra puoi selezionarlo esplicitamente. Il connettore PC usa il modello con cui è stato avviato.
3. Imposta da 1 a 200 disegni, tema, difficoltà, pubblico, stile e colori. Le istruzioni aggiuntive valgono per il lotto. Attiva la condivisione solo se vuoi rendere disponibili le carte approvate alle altre regie e hai il permesso di pubblicare.
4. Premi **Prepara i disegni**. Si può chiudere la pagina. La regia mostra quanti disegni sono stati prodotti e quanti sono stati approvati. Se il connettore segnala un errore o restituisce tre duplicati consecutivi il lotto si mette in pausa. Riprendilo dopo aver risolto il problema. La pausa sospende anche i ridisegni in coda per quel lotto. Una richiesta già inoltrata può completarsi. Fermare il lotto conserva le bozze già salvate e annulla i ridisegni pendenti. Dopo averlo fermato puoi chiedere un nuovo ridisegno singolo con **Rigenera** e conferma esplicita. Una richiesta già inoltrata può consumare il piano anche se il risultato viene scartato.
5. Seleziona **Da approvare** e premi **Esamina carta**. Controlla la figura completa e premi **Riproduci** per valutare l’ordine degli indizi. Il cursore permette di fermarsi in un punto preciso. Correggi la soluzione, inserisci fino a otto sinonimi separati da punto e virgola e controlla tema, pubblico e difficoltà. **Approva carta** salva le modifiche e rende disponibile quel disegno. La prossima bozza resta coperta finché non decidi di aprirla.
6. In regia manuale scegli **Indovina cosa disegno** fra le sfide al pulsante. Nel tabellone automatico attiva la prova, scegli il peso e la durata. Sono disponibili filtri per archivio, tema, pubblico e difficoltà. La regia mostra la disponibilità complessiva. All’avvio il server esclude i soggetti già usati nella stessa partita.

## Approvare il resto del lotto senza scoprire le risposte

L’elenco mostra i numeri e lo stato delle carte. Usa **Esamina carta** solo per i disegni che vuoi controllare. **Mostra soluzioni** consente la ricerca per soggetto e svela i nomi. Lascialo disattivato se intendi giocare.

1. Approva a mano almeno un disegno del lotto. Puoi controllarne altri, uno alla volta.
2. Scegli il lotto e premi **Approva le restanti**. Verifica quanti disegni sono già pronti, quanti devono ancora essere generati e se saranno privati o condivisi. Il comando riguarda il lotto selezionato, anche quando l’elenco è filtrato.
3. Premi **Conferma approvazione** per approvare le bozze idonee e le nuove carte dello stesso lotto man mano che superano i controlli. **Annulla** lascia la revisione manuale. Il server conserva il consenso solo in memoria per questo lotto. Puoi chiudere il browser. Un riavvio del server o un nuovo lotto ripristina la revisione manuale.
4. Durante la generazione puoi scegliere **Torna alla revisione manuale** per le carte successive. Quelle già approvate restano disponibili. Per escluderne una usa **Ritira**.

Le bozze salvate a mano, ritirate o passate dalla rigenerazione richiedono una decisione individuale. Un lotto fermato conserva le carte, con revisione individuale delle bozze rimaste. L’archivio registra solo lo stato di approvazione, senza distinguere il metodo usato. Tutti i disegni approvati partecipano alle stesse estrazioni. Per i volti l’approvazione rimane sempre individuale.

## Controllo dei disegni

Il contatore **Intero archivio** comprende tutti i lotti. Se il lotto selezionato è vuoto o i filtri nascondono alcune bozze, **Mostra tutte le bozze** seleziona **Tutti** e **Da approvare**, azzera la ricerca e ricopre le soluzioni.

Prima della revisione ordinaria il connettore controlla la bozza. Comunica al revisore la prima regola violata e, quando riguarda un tratto, il suo numero. Il revisore può correggere il disegno o confermare una bozza valida. Il connettore e il server ricontrollano sempre il risultato. Se la verifica fallisce, la regia mostra il motivo anche con le soluzioni nascoste. **Riprendi lotto** riparte dal conteggio salvato. Per gli errori precedenti all’aggiornamento il dettaglio del controllo non è recuperabile.

Ogni tentativo richiede al piano personale una generazione e una revisione. Nella modalità ordinaria il revisore verifica i tratti e può correggerli. La **verifica visiva senza soluzione**, facoltativa, sostituisce la seconda richiesta con una prova di riconoscimento. Il connettore crea un PNG dai tratti e invia soltanto l’immagine con una domanda neutra. Mostra in regia la risposta del modello. Il supporto alle immagini dipende dal modello e dal collegamento. Se il servizio rifiuta l’immagine, ferma il lotto e prepara le carte mancanti con la revisione ordinaria.

Il valore della revisione è indicativo. La verifica visiva del modello e l’approvazione del lotto sono due scelte indipendenti. **Salva in bozza** e **Ritira** escludono una carta dalle estrazioni successive. **Rigenera** richiede allo stesso piano una nuova versione del soggetto salvato e riporta la carta in bozza. In caso di errore puoi ancora esaminare la versione precedente. **Elimina** rimuove la carta dall’archivio. I turni già iniziati mantengono la copia della carta in uso.

## Regole e tempi

- Durata da 10 a 180 secondi. La matita completa il disegno nel primo 90% del tempo e lascia la figura intera sullo schermo nel tempo restante.
- Quando una squadra si prenota dal telefono ufficiale o dal pulsante associato, il disegno si ferma. Il telefono ufficiale invia la risposta scritta. Il server confronta la risposta con la soluzione e i sinonimi ammessi.
- Una risposta corretta assegna subito 3 punti alla squadra di turno o 2 a un’altra squadra. Dopo un errore valgono le penalità e le regole di riammissione scelte in regia. In caso di errore o tempo di risposta scaduto, dopo 1,5 secondi la matita riparte automaticamente dal punto salvato.
- Nel tabellone serve l’OK di tutti i telefoni ufficiali prima del conto alla rovescia. Se un telefono è fuori uso, dopo almeno un OK la regia può confermare un avvio di emergenza che viene registrato in cronologia. Se le carte disponibili sono insufficienti, amplia i filtri o approva altre carte. Se una carta viene ritirata durante l’attesa, il server verifica di nuovo l’archivio al via. Se la prova si blocca, aggiungi carte compatibili e usa il comando per riprovare.

## Dati e riproduzione

Il server salva primitive numeriche su una superficie 800 × 480. Sono ammessi solo segmenti, ellissi e curve cubiche con coordinate delimitate, da 4 a 64 tratti e sette colori. Nessun filmato, SVG esterno o codice del modello viene eseguito. La TV e i telefoni ricevono il tratto corrente con un anticipo massimo di circa 400 millisecondi per la riproduzione fluida fra aggiornamenti. Durante la prenotazione il server invia la porzione ferma. La soluzione e le varianti compaiono solo a turno concluso. Il commento di revisione rimane nell’archivio.

Il gioco usa il collegamento al server MoscoGame. Dopo l’approvazione delle carte la prova può funzionare anche con ChatGPT scollegato.
