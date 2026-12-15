# Controllo remoto Echo per MoscoGame

**Sul server Ubuntu** usa [Telecomando Echo](SERVER.md). Il server controlla l’Echo associato e può avviare la prova dall’elenco personale tramite operazioni musicali Alexa. La procedura seguente riguarda solo la variante sul PC.

## Variante sul PC

Il computer invia i comandi al singolo Echo tramite [alexa-remote2 9.0.0](https://github.com/Apollon77/alexa-remote). L'Echo usa il suo lettore di rete. Il computer non riproduce né inoltra i file, la TV mostra il tabellone e il telefono ufficiale invia il titolo. Il lettore `/audio` resta disponibile per i file locali.

**Sperimentale.** L'interfaccia Amazon è non ufficiale. Occorrono un Echo online, una sorgente personale abilitata per questo uso e una traccia con titolo, artista, ID, durata e posizione esposti dal dispositivo. Prima di organizzare una serata prova un solo brano. Alcune skill non espongono questi dati o non accettano i comandi di trasporto. Il connettore esclude Amazon Music e diversi servizi commerciali riconoscibili. Il nome della sorgente non certifica i diritti. [Requisiti Amazon Music, sezione 2.7](https://developer.amazon.com/docs/music/requ_AM-Program-Requirements.html).

## Avvio dal computer personale

Usa un computer di fiducia con browser e Node.js 24. Esegui i comandi nella copia aggiornata del progetto. Sul server Ubuntu non occorre aprire porte o installare servizi Alexa. Il protocollo lettore è quello di MoscoGame dalla PR #7.

1. In **Regia → Le mie risorse → Lettori audio**, registra ad esempio *Echo salotto*. Salva il codice mostrato una sola volta. Dedica un codice a un solo Echo.
2. Dalla radice del progetto esegui

```sh
cd tools/alexa
npm ci --ignore-scripts
npm test
npm start -- https://moscogame.littlefly.it
```

3. Controlla l'indirizzo della regia. Dopo la conferma il programma stampa un URL temporaneo su `127.0.0.1`. Aprilo sullo stesso computer. Il login Amazon Italia passa attraverso il proxy locale della libreria di terze parti `alexa-cookie2`, che tratta la sessione Amazon. Usalo solo se ti fidi della libreria e del computer. Non esporre la porta in rete, non condividere la pagina e non inserire credenziali Amazon nella regia. Completa l'eventuale secondo fattore nel browser. Il connettore richiede un nuovo accesso a ogni avvio.
4. Scegli il numero dell'Echo dedicato. Evita gruppi, annunci e display visibili ai partecipanti. Verifica prima il volume. Prepara sul dispositivo una tua traccia autorizzata tra 30 secondi e un'ora. Mettila in pausa al principio, entro il primo secondo. Premi Invio nel terminale, controlla titolo e artista e conferma con `SI`. Non occorrono file sul PC né Bluetooth.
5. Se l'Echo espone una coda stabile, puoi ripetere l'operazione per altri brani nella stessa coda prima della partita. La regia estrae fra quelli preparati. Per selezionare un altro brano serve il supporto al salto per ID. Se manca, prova una sola traccia già pronta. Non cambiare sorgente o coda nel corso della prova.
6. Scrivi `AVVIA` e incolla il codice lettore quando richiesto. Lascia aperto il terminale. Apri la TV associata alla stanza. In regia scegli **Indovina la canzone** e il lettore registrato. Imposta una durata inferiore alla durata dei brani. Per scollegarti attendi la fine del turno e premi Ctrl+C.

## Regole di funzionamento e limiti

Il connettore invia al gioco soltanto titolo, artista e durata per il catalogo. Il seriale Echo, la coda, gli ID del servizio e la sessione Amazon rimangono fuori dal backend MoscoGame. Il server risponde con identificativi opachi. Il connettore non accetta testo per Alexa, ricerche vocali o variazioni del volume. La libreria usa un file temporaneo per i dati del dispositivo durante il login. Il connettore lo rimuove all'uscita ordinaria. Un arresto forzato può lasciare la cartella temporanea `mosco-echo-*` sul computer. Revocare il lettore dalla regia interrompe il collegamento al gioco. Per revocare anche l'accesso Amazon usa la gestione dispositivi dell'account.

Il server avvia il tempo di risposta dopo la conferma della pausa. Il lettore ricontrolla identità, stato e posizione con una tolleranza massima di due secondi. Una conferma tardiva causa un fermo tecnico. La pausa finale confermata libera il lettore, lasciando intatta la coda. La libreria non offre un comando di arresto separato né il posizionamento assoluto. Dopo un'interruzione ripristina la stessa traccia in pausa al punto salvato. Se il connettore è stato chiuso, ripeti l'accesso, prepara le medesime tracce nello stesso ordine e attendi la conferma di stop prima di riprendere. Se non è possibile, ferma l'Echo, revoca il lettore e proponi l'annullamento.

La prenotazione vale dal momento di ricezione sul server. L'Echo può continuare a suonare durante la latenza di rete. Se manca Internet o termini forzatamente il processo, il lettore potrebbe proseguire autonomamente. Ferma l'Echo a mano. Un blocco locale evita di aprire due sessioni per lo stesso Echo sullo stesso computer. Non usare lo stesso Echo con più computer contemporaneamente.

## Collaudo

`npm test` controlla il protocollo con dispositivi simulati e la serializzazione reale della libreria senza accesso Amazon. Sul dispositivo verifica che il brano parta senza annuncio e che la prima prenotazione lo metta in pausa senza anticipare il titolo. Prova errore, ripresa unanime, risposta corretta, chiusura, revoca e perdita di rete. Controlla il ritardo fra prenotazione e silenzio effettivo. Il riscontro del servizio non misura il suono nella stanza. Nessun collaudo fisico è implicito nel superamento dei test automatici.
