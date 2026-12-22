# Test di integrazione MoscoGame

Avvia il backend con un database PostgreSQL di collaudo e un certificato HTTPS valido per `localhost`. Esegui i test dalla radice del repository con Python 3 e la sola libreria standard.

```bash
python3 -B tests/integration/run.py --ca-file /percorso/certificato-locale.pem
```

`--ca-file` accetta il certificato PEM autofirmato del backend locale o la sua CA di collaudo. Ometti l'opzione se il certificato è già attendibile per Python. I test verificano il certificato e il nome host. L'indirizzo predefinito è `https://localhost:8443`. `--base-url` permette di cambiare l'origine HTTPS di loopback.

In CI, attendi una risposta HTTP 200 da `GET /health` usando lo stesso certificato e poi esegui il comando. Il codice di uscita è diverso da zero se almeno un test fallisce. Usa un database effimero, perché i test creano account, carte, abbinamenti e partite. Ogni esecuzione genera identità nuove e usa carte locali. La verifica del permesso AI usa un account di prova a cui la generazione non è abilitata.

Per eseguire un solo scenario, passa il nome completo del test.

```bash
python3 -B tests/integration/run.py --ca-file /percorso/certificato-locale.pem \
  MoscoGameIntegration.test_official_transfer_and_competing_buzzes
```

| Area | Verifiche |
| --- | --- |
| Account | Autenticazione, attributi del cookie, revoca al logout, sostituzione della sessione, origine, intestazione obbligatoria e tipo di contenuto |
| Partite | Isolamento tra stanze attive, inviti, ruoli, trasferimento del telefono ufficiale, prenotazioni simultanee e richieste ripetute o scadute |
| Giochi | Verdetto automatico nelle prove pubbliche, conferma e contestazione nelle prove a carta segreta, rotazione e classifica, timer separati, scadenze, morphing e lavagna |
| Consensi | Pausa a maggioranza, penalità applicata una volta, ripresa unanime, compensazione da annullamento e ripresa dopo riconnessione |
| TV e SignalR | Abbinamento e uso singolo del codice segreto, sola lettura, viste filtrate, autorizzazione alla sottoscrizione e notifica della revisione via HTTPS Long Polling |
| ESP32 | API con token per squadra, esclusività del buzzer, modalità buzz/risposta/timer, finestra obsoleta, deduplicazione e revoca |

## Avvio delle prove a squadre

La suite principale verifica che solo l’esecutore possa avviare Parole vietate, Disegno, Mimo e Labiale. Fino a quel momento la carta resta nascosta e il tempo non scorre. I test coprono anche il conto alla rovescia del tabellone e il cambio di turno. In Parole vietate si passa alla carta successiva senza chiedere un altro avvio.

Per Disegno la suite principale prova la modalità su carta. Controlla che il caposquadra possa dichiarare «Risposto» entro il tempo e che basti la conferma di un caposquadra avversario. Un rifiuto fa ripartire il cronometro. La suite dedicata verifica il foglio digitale.

```bash
python3 -B tests/integration/drawing.py --ca-file /percorso/certificato-locale.pem
```

## Morphing e Personaggi

```bash
python3 -B tests/integration/portraits.py --ca-file /percorso/certificato-locale.pem
python3 -B tests/integration/people.py --ca-file /percorso/certificato-locale.pem
```

Le prove preparano schede Personaggi tramite un connettore simulato e allegano immagini sintetiche. Verificano che l’anteprima e la partita inizino dalla stessa maschera con il cappuccio rosso e terminino con i pixel esatti della foto approvata. Verificano anche il filtro del mazzo, la disattivazione e la sostituzione delle foto e il cambio di personaggio quando si ripete la prova. La suite principale controlla che una foto ritirata prima del conto alla rovescia blocchi il turno.

## Musica nel simulatore

```bash
python3 -B tests/integration/labs.py --ca-file /percorso/certificato-locale.pem
```

Il test usa una TV virtuale e un telecomando Echo simulato con due brani fittizi. Verifica che la regia debba inviare `labMusicConsent: true` sia per l’avvio manuale sia per il tabellone automatico. Controlla che il server rifiuti gli avvii dalle postazioni simulate, tenga nascosti titolo e artista durante la prova e ripristini lo stesso brano dopo un errore di Echo.

## Dieci partite concorrenti

```bash
python3 -B tests/integration/concurrency.py --ca-file /percorso/certificato-locale.pem
```

Il test prepara 10 stanze distinte con due squadre e una domanda privata per stanza. Avvia i quiz in parallelo e rilascia insieme 20 richieste di prenotazione. Per ogni stanza verifica una sola risposta di prenotazione riuscita, un solo conflitto, esito e punti assegnati una sola volta e accesso negato alle altre partite osservate.

Il report mostra lo scarto tra gli istanti di avvio delle richieste nei client e i tempi minimi, p50, p95 e massimi delle 20 richieste HTTPS. I percentili usano il rango più vicino e sono ripartiti anche per risposta riuscita e conflitto. Le misure includono TLS, elaborazione, accesso al database e scheduling sul banco locale. Il campione serve a una verifica di concorrenza locale. La latenza su WAN, il trasporto SignalR e la capacità massima richiedono misure dedicate.

## Ripristino dopo riavvio

Imposta `MOSCO_CHECKPOINT_NAME` e `MOSCO_CHECKPOINT_PASSWORD` per un nuovo account di collaudo. Usa un nome tra 3 e 32 caratteri e una password tra 12 e 128. Il file di checkpoint è nuovo e conserva la vista di gioco senza credenziali.

```bash
python3 -B tests/integration/run.py --ca-file /percorso/certificato-locale.pem \
  --prepare-checkpoint /percorso/checkpoint-test.json
```

Riavvia il processo backend mantenendo database, origine e certificato. Attendi che `GET /health` torni disponibile, poi verifica lo stato sospeso e completa la risposta prenotata prima del riavvio.

```bash
python3 -B tests/integration/run.py --ca-file /percorso/certificato-locale.pem \
  --verify-checkpoint /percorso/checkpoint-test.json
```

Il collaudo copre i contratti HTTP e SignalR. Installazione PWA/APK e hardware ESP32 richiedono le rispettive prove su dispositivi.

## Regressioni per i dispositivi e la rete

La suite copre registrazione permanente, accesso riservato al proprietario, stato online, sgancio automatico a fine partita, riassegnazione fra partite contemporanee, scarto di una pressione in ritardo, revoca e limiti distinti per sessioni sullo stesso IP. L'orchestrazione `scripts/test-api.sh` verifica anche gli indirizzi inoltrati prima e dopo il riavvio su un server HTTPS di test isolato.
