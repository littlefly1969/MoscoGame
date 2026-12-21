# Collaudo della versione di prova

**14 dicembre 2026** · [Progetto funzionale](PROGETTO_MOSCOGAME.md) · [Guida di avvio](../README.md) · [Esecuzioni GitHub Actions](https://github.com/littlefly1969/MoscoGame/actions)

La [verifica delle correzioni della PR #2](https://github.com/littlefly1969/MoscoGame/actions/runs/49176824688) ha superato i tre lavori. I 12 scenari API di questa esecuzione includono il riuso della scheda fra partite, la separazione fra proprietari e lo scarto di una pressione ritardata. Il browser ha registrato, associato e scollegato il pulsante. Compose è partito dopo il rinnovo del certificato con lo stesso file di configurazione. Il firmware e l'APK di debug sono stati compilati sia nel profilo standard sia con CA dedicata. L'esecuzione corrente comprende anche controlli per i proxy, i limiti di sessione e lo sgancio a fine partita. I valori dimensionali sotto si riferiscono alla prima build.

La [pipeline della prima versione](https://github.com/littlefly1969/MoscoGame/actions/runs/49153766005) ha completato con successo tutti e tre i lavori. Oltre alle prove descritte sotto, GitHub ha avviato i contenitori con Compose, verificato la salute del database e ricevuto via HTTPS la risposta di salute del server e la pagina TV.

## Verifiche storiche della prima versione

Queste evidenze si riferiscono alle build indicate sopra. Per verificare la versione con gli archivi per gioco segui i controlli successivi.

| Componente | Evidenza | Limite della prova |
| --- | --- | --- |
| Release .NET 10 | Soluzione compilata con SDK 10.0.405, zero errori e zero avvisi. Test deterministici del motore superati in 11 scenari | I punteggi e i valori iniziali restano da valutare giocando |
| Carte | Verifiche di validazione, contenuti duplicati, pacchetti e risposte AI simulate | La validazione automatica non certifica la correttezza editoriale |
| API HTTPS e PostgreSQL 18.7 | 11 scenari di integrazione superati, inclusi accessi negati, cambio del telefono ufficiale, segreti delle carte, isolamento TV e pulsanti, notifiche SignalR e timer | Ambiente locale con database temporaneo. [Dettagli delle prove](../tests/integration/README.md) |
| Recupero | Arresto e riavvio di Kestrel sullo stesso database. Ripristinate una risposta in corso e una seconda partita interrotta durante il conto alla rovescia | Non sono stati simulati guasti del disco, corruzioni del database o ripristini da backup remoto |
| Browser | Chromium con tre sessioni isolate. Registrazione, creazione squadre, codice di ingresso, associazione TV, quiz, prenotazione fuori turno, accordo e +2 visibili sulla TV | I profili desktop, telefono e TV usano dimensioni diverse dello stesso browser. Restano da provare installazione PWA, sospensione del telefono e Wi-Fi reale |
| TV | JDK 17, Gradle 8.9, Android SDK 35. Compilazioni debug e release, tre test JVM superati. Lint senza errori, due avvisi sulla struttura della schermata che ospita la WebView dinamica | La release va firmata con una chiave del gestore. Scegliere l'origine reale e collaudare telecomando, WebView e ripresa su Android TV e Fire OS. Vega OS escluso |
| ESP32 | Build ESP-IDF 5.5.3 per il target generico esp32. Immagine da 986.288 byte, 37% della partizione applicativa libero. Verificati checksum, hash, logica C e tre modalità API | Nessun firmware caricato su schede. Restano da validare GPIO, buzzer, batteria, contenitore e ordine di pressione con due moduli fisici |
| ChatGPT personale | Il test locale copre consenso, callback di loopback, PKCE, rifiuto di stato errato, retry controllato, lettura dello stream, revoca e carta importabile | Provider simulato. Il piano Plus dell'organizzatore non è stato usato né addebitato |

## Verifica delle fonti delle carte

Esegui questi controlli su una base dati di prova. Per la migrazione usa una copia di un'installazione precedente.

1. Con un account nuovo e senza carte condivise apri **Carte e archivi → Panoramica**. Verifica che i conteggi siano zero e che la regia segnali le carte mancanti per **Domande → Mazzo**. Nessun turno deve partire.
2. Importa una [domanda](../README.md#importare-una-carta), scegli il suo mazzo e avvia una prova manuale. Prova a riutilizzarla nella stessa partita. Verifica il blocco all'esaurimento. Aggiungi un'altra domanda al mazzo, premi **Aggiorna mazzi** e controlla che sia disponibile.
3. Sul tabellone programma più prove e ritira una carta necessaria prima che inizi il relativo turno. Verifica che prova, squadra e ordine non cambino. Ripristina la carta e premi **Riprova**.
4. Per **Parole vietate** prova sia il salto sia la conferma di un esito sull'ultima carta disponibile per il turno. Verifica che il turno termini, che il punteggio sia registrato una sola volta e che resti almeno una parola per ciascun turno successivo.
5. Confronta gli archivi prima e dopo l'[aggiornamento](ESERCIZIO.md#aggiornare-gli-archivi). Verifica importazioni, lotti, approvazioni e bozze. Ripeti l'avvio sullo stesso database e controlla che nessun mazzo si ripopoli automaticamente.

## Coda, approvazioni e statistiche

1. Con il [connettore aggiornato](../tools/plus/README.md#pianificazione-dei-lotti) avvia un lotto, metti in pausa la coda e aggiungi lotti di giochi diversi. Per 20 domande al 40%, 45% e 15% verifica 8 facili, 9 medie e 3 difficili. Prova anche percentuali che non sommano a 100 e una quantità di 1.001 carte. Entrambe devono essere rifiutate.
2. Sposta, modifica, duplica ed elimina lavori in attesa. Riavvia il server e verifica ordine e pausa. Riprendi la coda, controlla che proceda un lotto per volta e simula tre tentativi senza nuove carte. Verifica che il lotto diventi parziale e il successivo parta. Ferma un lotto e controlla che le bozze restino disponibili.
   Per **Domande** verifica anche il recupero finale con `tests/integration/editorial.py`. A 97/100, con 31 approvate e tre difficili mancanti, cinque gruppi a vuoto devono lasciare spazio al lotto successivo. Riprendi il primo lotto e simula altri tre rifiuti. Alla quarta consegna con più di tre proposte valide verifica il totale esatto di 100, il mix 40/45/15 e le stesse 31 approvazioni. Controlla che la memoria escluda i soggetti già usati. Con un generatore reale controlla a campione che Cultura generale vari gli ambiti e riservi gli esercizi di logica alle richieste esplicite.
3. Controlla che le soluzioni siano leggibili in generazione, revisione e gestione mazzi. Tieni un lotto in pausa e controlla che **Approva tutte** approvi solo le bozze idonee già conteggiate, escluse le foto. Riprendi il lotto e controlla che le nuove carte restino in bozza. A coda conclusa confronta il [riepilogo](../README.md#approvazione-a-fine-coda) con i risultati. Modifica una bozza dopo averlo aperto e verifica che la conferma richieda un aggiornamento.
4. Prova **Manuale** senza cambiamenti alle bozze. Applica **Selettiva** a un lotto, verifica le segnalazioni e controlla che gli altri lotti siano invariati. Con **Automatica** sull’intera coda controlla che restino da verificare i ritratti e le carte che richiedono una decisione individuale. Accoda un altro lotto e verifica che nasca in bozza.
5. In **Solo regia** avvia Disegno dal [telefono in prestito](../README.md#passare-il-telefono-per-una-prova-di-squadra). La vista di regia e la TV devono restare prive di soluzione. Premi **Nascondi** e verifica che la carta non si riapra. In Parole vietate prova un salto e una conferma avversaria.
6. Controlla le [statistiche](ESERCIZIO.md#statistiche-delle-carte) per ciascuna carta del turno reale. Annullalo e verifica che i totali tornino ai valori precedenti. Ripeti in laboratorio e verifica che i totali restino invariati.

I casi automatici sono in [tests/integration](../tests/integration) (`generation_queue.py`, `editorial.py`, `queue_review.py`, `song_bulk.py`, `sketches.py`, `people.py`, `roster.py`) e [tests/browser](../tests/browser) (`preparation.cjs`, `sketches.cjs`, `organizer.cjs`). Per la [pulizia globale](RESET-CONTENUTI.md) usa [il collaudo isolato](../tests/integration/reset-content.sh) su Docker locale con dati sacrificabili.

## Verdetto automatico e ripetizione

1. Prenota una domanda e invia una risposta errata. Controlla che l’avviso su TV e telefoni nasconda sia la risposta inviata sia la soluzione e che il tempo di gioco resti fermo. Dopo 1,5 secondi la prova riparte. Ripeti lasciando scadere il tempo di risposta.
2. Invia la soluzione da una squadra ammessa. Controlla la chiusura immediata, il punteggio e l’assenza di richieste di conferma.
3. In regia scegli **Ripeti prova**. Controlla la nuova carta, la rotazione della squadra di turno e il punteggio precedente. Annulla il secondo tentativo con una votazione e verifica che il primo mantenga i suoi punti.
4. Sul tabellone ripeti una prova al posto di quella prevista per il turno successivo. Verifica le nuove conferme di partenza e la disponibilità delle carte per le squadre successive. Questi casi sono coperti da `tests/integration/repeat.py`.

## Verifiche di fine partita

- Con la vittoria a punti imposta un traguardo di 3. In Parole vietate raggiungilo prima della scadenza, accetta una violazione e verifica che la prova continui. Se il punteggio finale è 2, deve partire il turno seguente.
- Nell’ultimo turno a giri lascia scadere il Morphing. Controlla prima il messaggio di tempo scaduto, il volto e il nome sui telefoni e sulla TV. Dopo la soluzione verifica la proclamazione, anche in caso di parità.
- Controlla che l’aggiornamento della pagina a proclamazione avvenuta mostri la classifica senza riavviare il conto alla rovescia.

## Collaudo multigiocatore e schermo acceso

Prima della simulazione prepara e approva più parole del numero di turni previsti, così da poter verificare anche salti e conferme. Dalla [regia sul PC](../README.md#simulare-più-telefoni-sullo-stesso-pc) apri un collaudo con le impostazioni iniziali. Scegli solo **Parole vietate**, avvia il tabellone e conferma da Mario, Anna e Marco. Controlla che Luca e gli avversari vedano la carta mentre Mario e la TV vedono il tempo. Apri Mario in una finestra separata e verifica che la disconnessione dal pannello blocchi anche quella finestra. Riconnettilo, poi assegna un punto con **Indovinato** e la conferma di un avversario.

Le prove automatiche in `tests/integration/labs.py` e `tests/browser/labs.cjs` controllano identità, permessi, azioni, punteggi e isolamento dalle partite normali. Gli indirizzi di collaudo richiedono la sessione dell’organizzatore. Se il proxy aggiunge una politica di sicurezza propria, verifica che consenta al solo pannello di incorporare i suoi schermi della stessa origine.

Segui [Musica in simulazione](PROVA_MUSICALE.md#musica-in-simulazione) a volume basso. Verifica sia la modalità manuale sia il tabellone. Con un solo telecomando disponibile controlla la preselezione e il nome dell’uscita. Con due telecomandi liberi verifica che la regia chieda quale usare. Controlla che l’avvio resti bloccato senza consenso e che il brano parta soltanto sull’uscita scelta.

`tests/browser/wake.cjs` simula il comportamento della Screen Wake Lock API. Per il controllo fisico usa un telefono con blocco automatico breve e HTTPS attendibile. Resta in sala d’attesa oltre il tempo di blocco, passa a un’altra app e torna alla partita. Controlla lo stato nel menu anche dopo una pausa. Disattiva la funzione, ricarica e verifica che la scelta persista. Riattivala, termina la partita e verifica che lo schermo torni a seguire le impostazioni del dispositivo.

## Prenotazioni simultanee

La prova locale ha creato 10 stanze indipendenti, ognuna con due squadre e una carta privata. Su 20 richieste HTTPS sono risultate 10 prenotazioni valide e 10 conflitti. In ogni stanza è stato assegnato un solo punteggio. Le letture incrociate sono state respinte.

Nell'esecuzione di riferimento con PostgreSQL 18.7, il tempo di andata e ritorno delle 20 richieste aveva mediana 42,12 ms e p95 49,19 ms. Gli avvii dei client erano distribuiti su 14,35 ms. I tempi includono TLS, processo server, scheduling e database sullo stesso ambiente Linux. Questo piccolo campione verifica la gestione dei conflitti. Non misura la distanza temporale minima distinguibile fra due pulsanti fisici né la latenza cloud.

Per confrontare il Wi-Fi diretto con un coordinatore locale servono due moduli e impulsi di riferimento comuni. La [guida firmware](../firmware/README.md) descrive quali misure raccogliere. Al momento il server assegna la prenotazione al primo comando valido che ottiene il blocco della stanza.

## Sicurezza

Sono stati eseguiti i test di autorizzazione e di sessione, `npm audit --omit=dev` per il sito e il controllo NuGet del backend, dipendenze transitive incluse. I due controlli dei pacchetti non hanno segnalato vulnerabilità note nelle fonti consultate al momento della prova.

ZAP 2.17.1 ha analizzato passivamente il percorso browser autenticato su localhost. La prima esecuzione ha segnalato l'autorizzazione agli stili inline. Il foglio di stile della pagina offline è stato separato e la CSP ammette ora solo gli stili della stessa origine. Nella seconda esecuzione, nessuna segnalazione alta o media. Le 24 osservazioni basse riguardavano HSTS assente sulle risposte locali. Le 10 informative riguardavano sessioni, cache e applicazione web. HSTS viene attivato fuori da Development per gli host supportati e va verificato sul dominio definitivo.

Prima del rilascio pubblico restano da eseguire una valutazione ASVS con evidenze, un DAST attivo autorizzato in staging, una revisione indipendente di permessi e gestione segreti e un ripristino completo da backup. Il profilo di prova è per un gruppo privato.

## ChatGPT personale

Il collaudo del connettore usa OAuth e risposte simulate, senza consumare un piano reale. Controlla la scelta del modello per lotto, la pianificazione dei soggetti, la generazione e la revisione separate, la riparazione di una bozza malformata e il rifiuto di risposte prive di revisione. Il server esegue nuovamente le verifiche di struttura e di gioco. Il test locale verifica anche il rifiuto di richieste di generazione diretta per Morphing.

Per il collaudo reale segui la [guida al connettore](../tools/plus/README.md). Prepara una domanda nel mazzo e scegli **AI dinamica · ChatGPT** per la stessa prova. Scollega il connettore prima della generazione e verifica che la prova non parta e che la domanda del mazzo resti disponibile. Ricollega il piano, modifica il tema e riprova. Controlla il modello e il risultato della verifica. Sul tabellone modifica **Guida le prossime prove AI** e verifica che le istruzioni si applichino alla prossima generazione, lasciando invariata la carta corrente. Controlla che TV e telefoni ospiti non ricevano le preferenze dell'organizzatore.

## Prova musicale

I test in `tests/integration/echo.py`, `songbook.py` e `labs.py` coprono il collegamento, le fonti e il consenso. In Chromium `tests/browser/song.cjs` controlla la preselezione, la riservatezza del titolo, la prenotazione e lo stop con un telecomando simulato. Verifica separatamente volume e ritardo sulla [postazione reale](PROVA_MUSICALE.md).

## Riproduzione

Dopo la compilazione descritta nel README, preparare un database PostgreSQL **di collaudo** vuoto e dedicato. L'account di prova deve poter creare le tabelle nel proprio schema. Impostare `ConnectionStrings__Postgres` nell'ambiente. Lo script usa la porta 8443, genera un certificato temporaneo e lascia i dati di test nel database. Richiede Bash, OpenSSL, curl e Python 3.

```bash
npm --prefix tests/browser ci
(cd tests/browser && npx playwright install chromium)
MOSCO_BROWSER_TEST=1 bash scripts/test-api.sh
```

Per ripetere l'analisi passiva, mantenere il backend di prova in esecuzione su `https://localhost:8443`, con la PWA compilata e i dati di collaudo. Impostare `ZAP_HOME` alla cartella di installazione di ZAP e lanciare `bash scripts/passive-check.sh`. Lo script avvia un proxy sul loopback, esegue il percorso in tre finestre, controlla che siano passati comandi autenticati e riporta il conteggio per classe di segnalazione. Il profilo del proxy viene rimosso alla chiusura. Il browser accetta il certificato temporaneo soltanto nel contesto di questo test locale.

## Dispositivi e distribuzione

Le istruzioni per costruire localmente i due progetti sono in [tv](../tv/README.md) e [firmware](../firmware/README.md). Quando il workflow è disponibile sul ramo predefinito, l'avvio manuale di **MoscoGame** in GitHub Actions accetta l'origine HTTPS della partita, senza percorso. A fine verifica conserva per sette giorni l'APK di debug e il firmware generico come artefatti di collaudo. Le build automatiche della PR usano un dominio dimostrativo. Per il dispositivo reale serve l'origine corretta. Wi-Fi e token del pulsante vanno configurati a parte.

Il gioco senza connessione è solo predisposto. La PWA mostra una pagina di riconnessione e non conserva in cache le carte o i dati di gioco. La gestione di una partita interamente offline, il coordinatore radio locale e le ulteriori prove musicali o di mimo sono sviluppi successivi.
