# Generare una carta con il proprio piano ChatGPT

Ogni organizzatore autorizza il proprio piano. La regia supporta un solo collegamento personale per volta, valido per le sue partite. La scelta del modello e il consumo dipendono dal piano autorizzato. Non servono chiavi API. Le credenziali di accesso vanno inserite solo nel sito di OpenAI.

## Server personale Ubuntu

Il profilo Docker di rilascio include il servizio `ai`. Usalo solo su un server personale che controlli e per cui hai verificato l’idoneità. Leggi le indicazioni di OpenAI per [software open source](https://developers.openai.com/siwc/token-sharing-open-source) e [macchine autogestite](https://developers.openai.com/siwc/token-sharing-open-source/self-hosted-vms). L’isolamento tecnico dei profili non costituisce un’autorizzazione a offrire servizi ospitati a terzi. Chi ha privilegi di amministrazione su Ubuntu o Docker può accedere ai segreti.

1. In **Regia → Carte e archivi → Configurazione AI** revoca l’eventuale collegamento locale e premi **Collega sul server**. Conserva la pagina aperta. Il codice dura dieci minuti e si usa una sola volta.
2. Sul PC Linux con il browser scarica **chatgpt-pair.py** dalla regia. Apri un terminale nella cartella del file e usa il comando della pagina con il tuo dominio. Basta Python 3.9 o successivo.

   ```bash
   python3 chatgpt-pair.py https://gioco.example.org
   ```

3. Incolla il codice al prompt nascosto. Verifica dominio e organizzatore prima di digitare `SI`. Scegli il tuo account nel browser e autorizza MoscoGame. Attendi la conferma nel terminale. Se il tentativo si interrompe genera un nuovo codice.
4. Controlla in regia il modello collegato. Puoi chiudere il terminale e spegnere il PC. Da un altro dispositivo accedi con lo stesso account MoscoGame e apri **Carte e archivi → Importa ed esporta → Genera**. Scegli **Domande**, genera un’anteprima e verifica il modello indicato.
5. Se OpenAI richiede una nuova autorizzazione, usa **Rinnova accesso** con lo stesso profilo. Per cambiare account usa **Revoca collegamento**. Il servizio elimina il profilo e tenta anche la revoca presso OpenAI. Se il servizio è irraggiungibile intervieni nelle impostazioni di ChatGPT e ripeti la revoca dalla regia quando torna disponibile.

Il programma Python intercetta il ritorno del browser su una porta temporanea di 127.0.0.1. Inoltra il codice OAuth alla regia via HTTPS. Solo il servizio sul server dispone del verificatore PKCE, scambia il codice e rinnova i token. Il programma sul PC termina dopo l’associazione. Proteggi anche i tratti di rete interni fra i proxy.

### Se la conferma non arriva

Una notifica di autorizzazione può precedere il salvataggio del profilo. Se il codice OAuth viene rifiutato con `invalid_grant`, il programma chiede una seconda conferma una sola volta, con la stessa registrazione e un codice nuovo. La scadenza originaria resta invariata. Scarica di nuovo il programma dalla regia dopo un aggiornamento.

Per un errore finale comunica solo la sigla `CHAT_…` mostrata dal programma. Il servizio stampa la stessa sigla in `docker compose logs ai`. La fase distingue il ritorno dal browser (`CALLBACK`), la configurazione (`DISCOVERY`), lo scambio del codice (`TOKEN`), la verifica dell’identità (`IDENTITY`), i permessi del piano (`PERMISSIONS`), la selezione del modello (`MODELS`) e il salvataggio cifrato (`SAVE`). Il suffisso `HTTP_…` indica lo stato ricevuto dal servizio esterno. Non condividere codici monouso, link di accesso, credenziali o log completi. Per verificare l’esito genera un’anteprima.

## Verifica dalla regia

In **Carte e archivi → Configurazione AI**, la dicitura **Profilo sul server** indica che è presente una sessione salvata. La regia non invia richieste di generazione all’apertura.

- **Controlla stato** interroga il catalogo dei modelli di OpenAI e cerca il modello del profilo. Se usi il connettore sul PC, controlla solo la presenza del connettore.
- **Test completo ChatGPT** invia una domanda di calcolo di prova attraverso lo stesso percorso delle carte, con le istruzioni standard. Consuma fino a due richieste e non salva la carta. Il pulsante **Interrompi** annulla l’attesa. Le richieste già partite possono consumare quota.

Un HTTP 2xx conferma la ricezione di una risposta. La generazione richiede eventi con testo e la conferma `response.completed`, anche se manca l’intestazione `text/event-stream`. Se ricevi `STREAM_HTML` verifica che la rete del servizio AI permetta di raggiungere OpenAI senza pagine intermedie. `STREAM_EMPTY` segnala un corpo vuoto, `STREAM_JSON` un documento senza eventi, `STREAM_ERROR` un errore strutturato. Per la diagnosi condividi solo fase, stato HTTP e codice mostrati in regia. Gli errori di rete, di accesso e di quota interrompono subito la preparazione. Ogni gioco controlla la bozza prima della revisione e verifica di nuovo il risultato. Il server conserva le carte valide e sostituisce le proposte respinte, incomplete o duplicate nei lotti. Se più tentativi consecutivi non aggiungono carte, il lotto diventa parziale e il server prosegue con il successivo. Il limite è di cinque per testi e musica e di tre per i volti. Per i disegni il limite è di tre, esteso fino a cinque quando l'ultimo scarto dipende dal livello o dalla quota già completa. Anche le richieste singole in regia possono richiedere fino a due sostituzioni per una carta non valida. Ogni tentativo usa il piano. Aggiorna anche il connettore locale, se lo usi, per avere i nuovi controlli e i dettagli della diagnosi.

- **Diagnostica ChatGPT** nell’anteprima e nella partita dell’organizzatore mostra i tempi per generazione, revisione e l’esito del controllo finale. Le durate del connettore escludono il tragitto browser-server. Un connettore PC precedente resta compatibile ma va aggiornato per trasmettere i tempi. Il risultato della prova in corso viene sostituito dalla prova successiva.

Per i personaggi si preparano fino a quattro schede per volta. Bozza e revisione hanno ciascuna un limite di 131.072 caratteri, comprese le sequenze di escape JSON. Lo stesso limite si applica ai piani editoriali e ai gruppi di più carte. Per le singole carte testuali restano 16.384 caratteri. `TEXT_SIZE` indica testo troppo lungo, `EVENT_SIZE` un singolo evento troppo grande, `STREAM_SIZE` il superamento del limite complessivo del flusso. Il comando **Riprendi** sul lotto in pausa conserva le schede già preparate e richiede quelle mancanti.

Per i lotti di personaggi, il revisore riceve gli errori locali della bozza nella seconda chiamata. Se la revisione contiene il numero previsto di schede ma alcune sono incompatibili, il server salva quelle valide e richiede solo quelle mancanti. La regia mostra la posizione nel gruppo, il campo e, quando disponibile, il numero dell’indizio. **Riprendi** richiede le sole schede mancanti. Una risposta con numero di schede errato o interamente invalida viene respinta. I messaggi di diagnosi non contengono nomi né testi delle schede.

Per segnalare un problema bastano fase, modello, tempi e codice `CHAT_…`, con l’eventuale stato HTTP e il codice riconosciuto del servizio. I codici `GENERATE` e `REVIEW` distinguono le due richieste. `VALIDATE_REJECTED` indica un gruppo senza proposte utilizzabili, `VALIDATE_JSON` una risposta illeggibile e `VALIDATE_INVALID` una carta incompatibile. Un errore di accesso HTTP 403 non implica da solo una sessione scaduta. Non condividere token, link di accesso o log completi. Il servizio non ritenta automaticamente una generazione.

## Alternativa sul PC con .NET 10

Per eseguire le richieste dal PC usa **Usa il connettore sul PC** se disponibile. Servono il .NET SDK 10, un browser sullo stesso dispositivo e una connessione a OpenAI. I passaggi seguenti riguardano solo questa modalità.

1. Apri **Regia → Carte e archivi → Configurazione AI → Collega ChatGPT**. Conserva il codice di 43 caratteri in un gestore di password personale. La regia lo mostra una volta sola.
2. Sul computer dove usi ChatGPT, apri un terminale nella radice di MoscoGame e avvia il comando mostrato in regia. Sostituisci il dominio dell’esempio con l’origine HTTPS del tuo server.

   ```bash
   dotnet run --project tools/plus -- connect https://gioco.example.org
   ```

3. Incolla il codice quando richiesto. Verifica dominio e nome dell’organizzatore, digita `SI` e autorizza il profilo nel browser. Avvia il connettore solo per una regia di tua fiducia, perché potrà inviare richieste che consumano il tuo piano. I parametri opzionali dopo il dominio sono il profilo locale, il modello e `--consent`.
4. Lascia aperto il terminale. In regia premi **Controlla stato** e seleziona **ChatGPT personale** quando vuoi generare una carta. Per giocare con le carte già pronte scegli i mazzi in regia. Il connettore accetta una richiesta alla volta e invia la carta dopo la revisione. Il server scarta le risposte tardive o non valide. Per le richieste ordinarie il connettore dispone di 85 secondi, con una scadenza lato server di 90 secondi. Per ogni ciclo dei nuovi lotti editoriali i limiti sono rispettivamente 230 e 240 secondi. Il piano non passa automaticamente alle API a pagamento.
5. Con **Ctrl+C** interrompi il servizio locale. Al riavvio usa lo stesso codice e autorizza di nuovo il profilo. Il codice di collegamento resta valido per le tue partite fino a **Revoca collegamento** o **Rigenera codice**. La revoca annulla anche la consegna di una carta in corso. Le richieste già inviate a OpenAI possono comunque consumare quota.

Il server memorizza l’impronta del codice MoscoGame. Il computer dell’organizzatore mantiene i token OAuth in memoria e li rinnova durante l’uso. La regia vede il nome del modello e riceve il risultato della revisione. Aggiorna il connettore insieme alla regia per usare il protocollo 2. Proteggi anche la rete tra eventuali proxy interni perché il codice è un segreto di accesso.

## Generazione dalla regia

In **Carte e archivi → Generazione** scegli il gioco e prepara un lotto. Controlla le carte in **Revisione** e verifica quelle disponibili in **Gestione mazzi**. Con il profilo sul server puoi indicare un modello disponibile sul tuo piano. Con il connettore sul PC puoi usare il modello attivo sul connettore. La scelta vale per l’intero ciclo di generazione e verifica. Se il modello richiesto è indisponibile la richiesta si ferma.

In regia scegli la fonte per ciascuna prova. Il gioco parte senza mazzi iniziali. Se la fonte manca o fallisce, il tabellone si ferma sulla prova prevista e puoi riprovare dopo aver risolto il problema.

| Prova | Preparazione dell’archivio | Generazione durante la partita |
| --- | --- | --- |
| Domande, Disegno, Lettura delle labbra, Scova la parola, Ghigliottina, Mimo, Metti in ordine | Lotti testuali o importazione JSON | Sì, una carta per volta |
| Indovina chi sono | Carte con cinque indizi, importazione JSON o schede di personaggi | Sì, per la carta testuale |
| Parole vietate | Lotti di più parole o importazione JSON | Solo mazzo. Se le carte finiscono durante il turno, il turno termina |
| Indovina cosa disegno | Disegni AI da verificare e approvare prima di giocare | Solo disegni pronti |
| Morphing | Maschera con il cappuccio rosso e foto attive dei Personaggi approvati | Solo immagini pronte |
| Indovina la canzone | Schede in Canzoni | ChatGPT può proporre titolo e artista per Echo |

Per guidare le prove dinamiche indica tema, difficoltà e istruzioni per gioco. La regia combina il tema generale e quello della prova fino a 300 caratteri complessivi, e le istruzioni generali e quelle della partita fino a 1.200. Puoi modificare queste indicazioni per le prossime prove anche a tabellone avviato.

Il primo messaggio combina le regole del gioco con le preferenze dell’organizzatore. Il secondo invia i parametri e la bozza al revisore. Con la verifica visiva il secondo messaggio invia il disegno senza soluzione. Nei nuovi lotti invia anche la platea per stimare la difficoltà del riconoscimento. Connettore e server validano il risultato prima dell’uso. La revisione automatica riduce gli errori senza garantire esattezza o adeguatezza al pubblico.

### Pianificazione dei lotti

Aggiorna insieme API, interfaccia e servizio ChatGPT. Il connettore PC comunica la capacità di revisione individuale al momento del collegamento. I PC precedenti usano la pianificazione compatibile. Le partite in corso e le sostituzioni singole mantengono le regole del turno.

Per ogni gruppo il modello riceve tema, pubblico, preferenze, fino a 2.000 esclusioni sintetiche e le indicazioni sui posti da coprire. Sceglie direttamente le proposte. Una seconda chiamata valuta le carte senza il livello richiesto. Ogni proposta testuale o scheda personaggio ha una posizione univoca. Il revisore può confermarla, riscriverla o scartarla. Le conferme passano comunque per i controlli locali e il server rivalida il risultato.

Il massimo è di 12 carte per Ghigliottina, 8 per domande e prove brevi, 6 per Parole vietate, 4 per personaggi e ordinamenti. Disegni vettoriali e canzoni mantengono le verifiche dedicate, un elemento alla volta. In modalità mista la regia conserva i livelli stimati fino a esaurimento della rispettiva quota. In modalità fissa accetta soltanto il livello scelto. Le tre fasce dei volti corrispondono a 1–2, 3 e 4–5.

Nei gruppi misti il generatore anticipa le carte difficili mentre restano posti anche nelle altre fasce. Per esempio, con 40 facili, 45 medie e 15 difficili ancora da creare, il primo gruppo di 12 punta a 3 facili, 3 medie e 6 difficili. Per disegni e brani parte dalla fascia più alta ancora aperta e può provare un'altra fascia dopo uno scarto. Le quote finali restano quelle impostate. Il generatore confronta alternative adatte alla prova e cambia strategia nei tentativi successivi. Le proposte valutate in una fascia già piena entrano fra le esclusioni sintetiche del lotto. Il revisore non riceve la strategia, il numero del tentativo o il livello richiesto.

Espandi il riepilogo in coda per vedere il modello dell’ultimo gruppo, il livello di ragionamento se restituito e le cause di scarto. Il selettore del profilo server mostra i livelli disponibili quando il catalogo li comunica. Il connettore lascia il ragionamento predefinito del modello. I dati aggregati sono aggiornati insieme alle carte e rimossi eliminando il lotto. La diagnostica conserva solo identificatori e conteggi controllati.

Per la scelta musicale OpenAI riceve i titoli e gli artisti già giocati da escludere. La riproduzione avviene su Echo. Abilita il linguaggio esplicito solo per una platea interamente adulta. Evita dati sensibili o segreti nelle descrizioni.

## Generazione e importazione da file

Il comando singolo prepara una carta testuale per un pubblico familiare a difficoltà media. Per Parole vietate il file contiene tutte le carte revisionate della serie. Usa il collegamento alla regia per personalizzare il pubblico o preparare più lotti.

Dalla radice del repository, esegui uno di questi comandi con un nome di file ancora libero.

```bash
dotnet run --project tools/plus -- quiz "Piccoli enigmi di logica" quiz.json
dotnet run --project tools/plus -- words "Animali del bosco" parole.json
dotnet run --project tools/plus -- draw "Oggetti della cucina" disegno.json
dotnet run --project tools/plus -- lips "Frasi buffe in famiglia" labbra.json
dotnet run --project tools/plus -- discover "In vacanza al mare" scova.json
dotnet run --project tools/plus -- guillotine "Natura" ghigliottina.json
dotnet run --project tools/plus -- mime "Sport" mimo.json
dotnet run --project tools/plus -- person "Scienziati" personaggio.json
dotnet run --project tools/plus -- order "Invenzioni" ordine.json
```

1. Nel browser scegli l’account e, alla prima registrazione, autorizza MoscoGame a usare il tuo piano ChatGPT.
2. Controlla il JSON salvato. Per importarlo, in MoscoGame apri **Carte e archivi → Importa ed esporta → Importa JSON**, indica il nome del mazzo, scegli il file o incolla il contenuto e premi **Approva e importa**.

Per **Lettura delle labbra** la frase segreta va in `answer` (da una a sei parole, massimo 48 caratteri), con `prompt` vuoto. Per **Scova la parola** usa un indizio di massimo 60 caratteri in `prompt`. La soluzione in `answer` contiene un’unica frase di 3–9 parole, ciascuna da 1 a 12 caratteri, per un massimo di 55 caratteri inclusi gli spazi. Lascia `variants` vuoto e controlla gli accenti prima di importare la carta.

Dopo il nome del file puoi indicare un profilo locale (predefinito `personale`) e poi lo slug di un modello. Usa un profilo diverso per ogni account o workspace. A ogni collegamento il programma interroga l’elenco autorizzato dell’account. In automatico preferisce i modelli GPT generali visibili, poi le varianti per il codice e quelle leggere. In ogni fascia confronta numericamente versione principale e secondaria, preferisce Pro a parità di versione e conserva l’ordine del catalogo per gli altri pareggi. I modelli non riconosciuti restano come ultima scelta. È una stima, perché l’elenco non fornisce una classifica di qualità. Il terminale mostra il modello scelto. Uno slug esplicito deve essere disponibile per l’account. Per rivedere il consenso di un profilo esistente aggiungi `--consent`. [Registrazione e accesso](https://developers.openai.com/siwc/token-sharing-open-source/sign-in) · [Modelli e inferenza](https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference)

## Uso del piano e credenziali

- Le due richieste usano il piano autorizzato e impostano `store: false` sulla Responses API. Per il piano Plus il limite di cinque ore è condiviso con le altre app che usano il piano. [Gestisci l’uso in ChatGPT](https://chatgpt.com/settings/usage) · [Account e sessioni](https://developers.openai.com/siwc/token-sharing-open-source/profiles-and-sessions)
- Il profilo locale conserva il client ID emesso da OpenAI, l’identificativo verificato dell’account e, in un file separato, l’identificativo dell’installazione. I token restano in memoria durante il comando. All’uscita controllata il programma tenta di revocare la sessione rinnovabile. Per scollegare l’app o rivederne l’accesso, apri le impostazioni di ChatGPT. [Account e sessioni](https://developers.openai.com/siwc/token-sharing-open-source/profiles-and-sessions)
- Il flusso è in anteprima. La disponibilità dipende da account, workspace e politiche OpenAI. In modalità file, se l’accesso o la quota impediscono la generazione, il comando termina senza produrre un file e senza passare a un altro metodo di fatturazione. [Limiti dell’anteprima](https://developers.openai.com/siwc/token-sharing-open-source/preview-limitations) · [Errori e recupero](https://developers.openai.com/siwc/token-sharing-open-source/errors-and-recovery)

## Verifica locale

```bash
dotnet run --project tools/plus -- --self-test
```

Il test usa una callback su `127.0.0.1`, un servizio OpenAI simulato e una cartella temporanea. Verifica registrazione, PKCE, rifiuto di uno `state` errato, recupero da `invalid_grant`, controllo del consenso, rinnovo, rotazione del token e revoca, completamento dello stream e validità del JSON per l’importazione. Verifica anche la scelta del modello per lotto, la correzione di una bozza malformata, il rifiuto della vecchia selezione da elenco, il blocco della generazione di Morphing e la revoca fra le due chiamate. Usa soltanto credenziali simulate e lascia chiuso il browser.

### Archivio disegni AI

Il lavoro `sketch` prepara una carta per volta. Il collegamento trasporta un elenco limitato di soggetti da evitare, i parametri del lotto e le istruzioni editoriali. La verifica visiva opzionale richiede un modello che accetti immagini. Il connettore stesso genera il PNG dai tratti numerici validati. Puoi usare la revisione ordinaria con un modello testuale. Aggiorna anche il connettore PC se lo utilizzi. Vedi [preparazione del lotto, revisione e partita](../../docs/DISEGNI.md).
