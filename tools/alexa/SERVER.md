# Comandare un Echo dal server Ubuntu

Il servizio facoltativo resta sul server di casa. Dopo il primo collegamento puoi spegnere il PC. L’Echo deve avere Internet ed essere disponibile nello stesso account Alexa, anche quando lo sposti su un’altra rete. Ogni Echo usa un processo e un profilo separati.

**Sperimentale, solo per un impianto personale fidato.** Il servizio usa la libreria non ufficiale `alexa-remote2`. Per autorizzare il dispositivo usa il proxy di accesso locale di `alexa-cookie2`, che tratta anche i dati di accesso. Chi controlla il server o Docker può accedere alla sessione Amazon, che può avere permessi più ampi del controllo musicale. Valuta questi rischi prima di procedere. Non inoltrare questa porta su Internet, non inserire credenziali Amazon nella regia e non condividere codice, inviti o file. Non usare il servizio per ospitare le credenziali di terzi.

Il servizio invia operazioni musicali all’Echo. Non si registra al programma API Amazon Music e non scarica o distribuisce audio. Non c’è una certificazione Amazon per questo software. Verifica le [condizioni di Amazon Music](https://digprjsurvey.amazon.com/csad/help/node/201380010) e i diritti per l’uso previsto. I [requisiti per prodotti del programma sviluppatori](https://developer.amazon.com/docs/music/requ_AM-Program-Requirements.html) escludono l’utilizzo dei contenuti nei quiz. Il controllo remoto non attribuisce ulteriori diritti.

## 1. Associazione iniziale

Aggiorna prima la versione di MoscoGame su Ubuntu. Verifica che il dominio pubblico della regia sia raggiungibile in HTTPS dal server e che l’Echo sia già configurato nell’app Alexa. Controlla il volume e disattiva eventuali gruppi di altoparlanti.

1. Sul PC Linux con il browser apri **Regia → Le mie risorse → Telecomando Echo**. Inserisci un nome, per esempio *Salotto*, e scegli **Associa Echo**. Il codice dura dieci minuti.
2. Dallo stesso PC apri una sessione SSH verso Ubuntu. Sostituisci `utente@server` con la destinazione SSH già funzionante e usa la stessa porta SSH che utilizzi normalmente. Se sei fuori casa l’indirizzo privato richiede la VPN o un percorso già disponibile. Il tunnel è limitato al PC.

   ```bash
   ssh -o ExitOnForwardFailure=yes -L 127.0.0.1:48231:127.0.0.1:48231 utente@server
   ```

3. In quella sessione su Ubuntu esegui

   ```bash
   cd /opt/moscogame
   bash deploy/echo.sh pair salotto
   ```

4. Incolla il codice nascosto al prompt. Controlla dominio, nome organizzatore e nome Echo. Se sono corretti digita `SI`. Quando il terminale lo indica, apri sul PC [la pagina locale di accesso](http://127.0.0.1:48231/). Completa l’accesso Amazon Italia, incluso l’eventuale secondo fattore. Hai cinque minuti. Seleziona nel terminale il numero dell’Echo. Attendi **Echo associato**.
5. Sullo stesso server avvia il servizio persistente.

   ```bash
   bash deploy/echo.sh start salotto
   bash deploy/echo.sh status salotto
   ```

6. Dopo **Telecomando pronto**, premi **Aggiorna Echo** in regia. Puoi chiudere SSH e il PC. Se cambi Echo ripeti la procedura con un altro nome di servizio. Associa un solo servizio a ogni altoparlante.

### Se compare un errore 404 dopo la conferma sul telefono

Torna al terminale sul PC. Se appare **Numero del tuo Echo**, scegli il dispositivo e attendi **Echo associato**. Se il terminale segnala che l’accesso è fallito, chiudi le schede del tentativo precedente. Verifica di avere l’immagine aggiornata del gioco e ripeti l’associazione con un codice valido e il tunnel SSH attivo. Apri l’indirizzo indicato in una nuova finestra privata sullo stesso PC. L’accesso Amazon ha un limite di cinque minuti.

Gli avvisi di deprecazione di Node non indicano da soli un fallimento. Il proxy richiede risposte non compresse e lascia che Node calcoli la dimensione dopo la riscrittura dei link. Se il problema persiste, annota il messaggio finale del terminale senza condividere indirizzi di ritorno, codici, cookie o dati personali. Non cancellare i volumi del telecomando per riprovare.

## 2. Prova di Indovina la canzone

- In **Telecomando Echo** seleziona la partita e apri **Brani per la prova**. Scrivi fino a 100 righe, ciascuna nel formato `Titolo - Artista`. Premi **Salva brani**. Inizia con un solo brano di durata superiore alla prova e disponibile nella tua versione di Amazon Music.
- Apri la TV associata e lasciala in primo piano. Nella partita seleziona **Indovina la canzone**, **Catalogo del lettore** e il lettore **Echo · Salotto**. La scelta avviene fra i titoli salvati. Non devi aprire l’app Alexa per avviare ogni singola canzone.
- Se scegli ChatGPT, la selezione può usare i titoli e gli artisti scritti da te solo col consenso esplicito in regia. L’AI non riceve audio, cronologia né informazioni restituite da Alexa.
- Il servizio chiede al dispositivo di cercare il titolo e l’artista. Verifica il brano e lo stato prima di dare conferma. La prima prenotazione fa partire la pausa. Il tempo di risposta decorre dopo il riscontro del dispositivo. In caso di errore, dopo le conferme di ripresa si continua dalla posizione salvata. Alla chiusura il lettore conferma la pausa finale. I comandi manuali e lo spostamento sono disattivati durante la prova.
- Se Alexa sceglie una versione diversa, non espone i metadati, cambia coda o risponde in ritardo, può intervenire un fermo tecnico. Il controllo non garantisce il silenzio istantaneo, né può impedire ad Alexa di pronunciare il titolo. Prima di giocare con le squadre collauda un brano, prenotazione, ripresa e chiusura. Se necessario ferma l’Echo dall’app o a voce. Per file autorizzati rimane disponibile il [lettore su PC](README.md).

## 3. Aggiornamento e rimozione

Dopo un aggiornamento di MoscoGame riesegui `bash deploy/echo.sh start salotto` per ricreare il servizio con l’immagine installata. Il profilo cifrato e la chiave risiedono in volumi Docker distinti. Il processo di associazione usa temporaneamente il loopback di Ubuntu. Il servizio ordinario usa solo connessioni in uscita.

- Per spostare l’Echo, seleziona un’altra partita. Per toglierlo dal gioco scegli **Nessuna · solo telecomando**.
- Per fermare il processo senza eliminare l’associazione usa `bash deploy/echo.sh stop salotto`.
- Per eliminare il collegamento ferma l’audio, scegli **Revoca Echo** nella regia e poi esegui `bash deploy/echo.sh forget salotto`. Il comando chiede di digitare `ELIMINA` prima di cancellare i due volumi. Rimuovi anche l’autorizzazione nelle impostazioni dei dispositivi Amazon. Un servizio spento non può ricevere la revoca fino al riavvio.
- Se Amazon richiede una nuova autenticazione, conserva le tue righe di brani, rimuovi il collegamento scaduto e ripeti l’associazione.
