# MoscoGame

[GNU General Public License v3.0](LICENSE) · La licenza si applica al gioco e ai connettori personali. I brani scelti dai giocatori restano soggetti ai diritti dei rispettivi titolari.

Una serata di giochi a squadre con regia, telefoni e schermo condiviso. Il tabellone può guidare la partita in autonomia oppure lasciare la scelta di ogni prova alla regia. Il server conserva la partita, assegna le prenotazioni e mostra a ciascun giocatore soltanto i contenuti consentiti.

**Versione di prova per gruppi privati.** Il repository comprende i sorgenti, il profilo di avvio locale, la verifica automatica e i progetti per Android TV, Fire OS ed ESP32. Per giocare sullo stesso computer bastano due sessioni browser separate. Il primo avvio funziona con il catalogo incluso, senza account AI o chiavi a pagamento.

[Progetto e regole](docs/PROGETTO_MOSCOGAME.md) · [Esiti del collaudo e limiti](docs/COLLAUDO.md) · [API, configurazione e sicurezza](docs/ESERCIZIO.md) · [TV](tv/README.md) · [Pulsanti](firmware/README.md) · [ChatGPT personale](tools/plus/README.md)

![Pagina iniziale di MoscoGame](docs/anteprima/home.png)

## Installazione su Ubuntu con Docker

Per il server AMD64 seguire la [guida al rilascio dietro Apache e Nginx](deploy/README.md). GitHub Actions prepara l'immagine della piattaforma e la prova con entrambi i proxy. Il profilo server richiede HTTPS pubblico e registrazione su invito. Si può terminare TLS sul proxy di ingresso e successivamente passare da Apache a Nginx diretto mantenendo i container. Il profilo con TLS interno rimane disponibile. Il primo gestore genera sul server il proprio codice di attivazione. Solo chi vuole un account ha bisogno di un invito. Per giocare come ospite basta il codice della partita.

## Prima partita sul computer

Servono Docker con Compose v2, Bash e OpenSSL. Da Windows si può usare WSL con Docker Desktop. Eseguire i comandi alla radice del progetto.

```bash
bash scripts/prepare-local.sh
docker compose up --build -d
curl --cacert certs/localhost.pem https://localhost:8443/health
```

La preparazione crea password casuali in `.env` e un certificato locale valido 30 giorni. Si esegue una sola volta. Per le prove nel browser, autorizzare il certificato pubblico `certs/localhost.pem` nel profilo di test per localhost. Conservare il file con la chiave privata e le password sul computer. Il servizio di prova ascolta soltanto sul computer locale.

Per rinnovare il certificato di **localhost** eseguire `bash scripts/prepare-local.sh --renew-cert`, poi `docker compose up -d --force-recreate --no-deps game`. Autorizzare il nuovo `certs/localhost.pem` nel profilo di test e rimuovere il vecchio certificato. Conservare `.env` per mantenere l'accesso al volume PostgreSQL.

1. Aprire [MoscoGame](https://localhost:8443), scegliere **Organizza una partita** e registrarsi con nome e password di almeno 12 caratteri.
2. Creare una partita, aggiungere due squadre e unirsi alla prima. L'organizzatore può anche restare fuori dalle squadre.
3. In un altro profilo browser, entrare con il codice, scegliere un soprannome come ospite e unirsi alla seconda squadra. Il primo componente diventa il telefono ufficiale. Un nuovo accesso allo stesso account sostituisce la sessione precedente.
4. Facoltativamente, in una terza sessione aprire [Modalità TV](https://localhost:8443/tv). Scegliere **Mostra codice TV**, poi nella regia aprire **Dispositivi e regole** e confermare quel codice.
5. Per provare la modalità manuale, scegliere **Regia manuale** in **Modalità di gioco**. Selezionare **Domande**, impostare i secondi di risposta e premere **Avvia la partita**. Prenotarsi da un telefono ufficiale e confermare la risposta. Una squadra avversaria propone l'esito. La squadra interessata accetta o contesta.
6. In **Gestisci partita** scegliere **Salva e sospendi**. Dalla regia si può rientrare nella stanza e riprendere la stessa prova.

Per fermare e riavviare i contenitori usare `docker compose stop` e `docker compose start`. I dati risiedono nel volume PostgreSQL. Evitare di cancellare il volume se si vogliono conservare partite e account.

**Per TV e pulsanti ESP32** usare un nome DNS con certificato pubblico riconosciuto da entrambi. L'APK standard usa le CA di sistema e l'ESP32 il bundle ESP-IDF. Installare una CA sul telefono non estende la fiducia agli altri dispositivi. Per reti private sono disponibili le procedure di compilazione [TV](tv/README.md) e [ESP32](firmware/README.md) con una CA dedicata.

**Regia → Le mie risorse** raccoglie TV, ESP32 e collegamento ChatGPT dell’organizzatore. Apri **Le mie TV** per registrare lo schermo col primo codice, poi assegnalo alle tue partite in **Dispositivi e regole**. Puoi scollegare e riutilizzare i dispositivi oppure revocarli. Per una TV di passaggio usa l’associazione temporanea da browser.

In **Dispositivi e regole**, registra ogni pulsante una volta e scrivi la credenziale sulla scheda. Selezionalo per assegnarlo alla squadra. Con un pulsante registrato online la prenotazione dal telefono ufficiale è disabilitata. Dopo 25 secondi senza segnale torna disponibile automaticamente. Per le associazioni temporanee precedenti scollega manualmente il pulsante se è scarico o per spostarlo. La chiusura della partita libera automaticamente le schede. La sospensione mantiene le assegnazioni.

**Per giocare con più telefoni** serve un indirizzo HTTPS raggiungibile da tutti, con certificato attendibile anche sui dispositivi. Il QR usa l'indirizzo aperto dalla regia. Su ciascun telefono, `localhost` indica quel telefono. Leggere la [configurazione di rete](docs/ESERCIZIO.md) prima di aprire il servizio in LAN o in cloud.

## Simulare più telefoni sullo stesso PC

1. Accedi una volta in **Regia** e scegli **Simula una partita**. Funziona anche in una finestra in incognito.
2. Scegli da 2 a 6 squadre, da 1 a 4 giocatori per squadra e fino a 2 TV. Puoi cambiare i nomi e variare il numero di giocatori di ogni squadra. Il primo di ciascuna parte come telefono ufficiale.
3. Premi **Avvia simulazione**. Dal riquadro **Regia** scegli il tabellone o la regia manuale. Agisci in ciascun telefono per confermare, prenotarti, rispondere o votare.
4. Usa le icone del riquadro per ingrandirlo, aprirlo in una finestra separata oppure disconnettere e riconnettere la postazione. Per riprendere la prova vai in **Regia → Mostra → Collaudi**.

Ogni finestra aperta dal pannello conserva il proprio ruolo anche dopo un aggiornamento. Aprire due volte lo stesso riquadro mostra lo stesso giocatore. Per giocatori diversi scegli riquadri diversi. Tutte le finestre richiedono la sessione dell’organizzatore. Tieni il pannello sul tuo PC perché include anche le carte private.

Ogni organizzatore può tenere aperte due simulazioni oltre alle 20 partite reali. Il collaudo usa il motore di gioco. Puoi sospenderlo o terminarlo ed eliminarlo dalla regia. Non prevede codici d’ingresso, dispositivi fisici o prove musicali. Se scegli la generazione con IA, la richiesta è reale e può consumare credito.

## Tabellone automatico

1. Crea la partita. In sala d’attesa scegli i giri, le prove e i pesi. La quota di ciascun gioco è il suo peso diviso per la somma dei pesi. Il numero di turni è dato dai giri moltiplicati per le squadre. I modelli salvati nel browser includono giri e impostazioni del tabellone. Scegli ogni volta lettore, fonte, consensi e profilo.
2. Controlla **Salti per turno · Parole vietate** e, se hai attivato il Morphing, scegli la fonte delle immagini. Il tabellone usa i tuoi volti attivi con una maschera oppure le tue sequenze PNG importate. Controlla che ci siano abbastanza soggetti diversi.
3. Premi **Avvia il tabellone**. Prima di ogni prova, inclusa la prima, ciascun telefono ufficiale preme **Sono pronto**. Lo schermo elenca le squadre mancanti. Il conto alla rovescia parte all’ultimo OK. Se un telefono è fuori uso, dopo almeno un OK solo la regia può scegliere **Telefono fuori uso? → Conferma avvio di emergenza**. La cronologia registra chi è intervenuto e le squadre mancanti. Il comando vale per una sola prova e non sostituisce il telefono per le risposte. La regia può chiudere la pagina se non è anche telefono ufficiale. Tieni accesi gli eventuali lettori, la TV per la musica e il connettore locale se lo usi. Se l’organizzatore è anche telefono ufficiale deve restare disponibile come giocatore.
4. I telefoni continuano a convalidare gli esiti e a risolvere le votazioni. A fine turno la classifica rimane visibile per l’intervallo scelto. La preparazione può richiedere più tempo per le carte generate. Apri **Tabellone** per vedere lo storico e i turni rimanenti.

Il server salva un calendario privato. Arrotonda le quote complessive con il metodo dei maggiori resti e distribuisce i turni residui tra squadre, con scarto massimo di uno per tipo di prova. Cerca di distanziare le ripetizioni rispettando le quote. Ogni prova comune conta per la squadra di turno anche se i punti vanno ad altri. Un annullamento conserva il turno e compensa i punti. Se manca una risorsa, il server può anticipare una prova successiva della stessa squadra. Se non ci sono alternative, ripristina la risorsa e premi **Riprova** da un telefono ufficiale o dalla regia.

La coda di preparazione contiene una sola prova futura per stanza. Le carte restano sul server fino al via. In Parole vietate si gioca fino allo scadere del tempo o all’esaurimento delle carte disponibili. Alla scadenza si mostra al massimo la carta precedente risolta o passata. Il catalogo conserva almeno una carta per ciascun turno successivo previsto di Parole vietate.

Se il server si riavvia durante il conto alla rovescia, il conteggio riparte per intero. Una prova in corso viene sospesa per conservare i tempi. Nel tabellone, dopo un fermo tecnico del server, un telefono ufficiale può riprendere la prova. Per la musica e per una sospensione volontaria interviene la regia.

## Telefono e recupero

Apri MoscoGame via HTTPS e scegli **Installa MoscoGame**. Su iPhone usa Safari, Condividi e Aggiungi alla schermata Home. Durante il gioco apri **Menu partita** per classifica, storico, ruoli e richieste di pausa o annullamento. I voti e le azioni urgenti restano nella schermata principale.

**Mantieni schermo acceso** è attivo per impostazione predefinita sui telefoni. Puoi disattivarlo in sala d’attesa o dal **Menu partita**. La scelta resta nel browser. Su HTTPS, finché la partita è in primo piano, MoscoGame chiede al dispositivo di mantenere acceso lo schermo anche nelle pause. Al rientro ripete la richiesta. All’uscita o a fine partita la rilascia. Il browser o il risparmio energetico possono impedirlo. In quel caso controlla l’avviso nel menu e usa il pulsante per riprovare, se disponibile.

- Con la sessione valida riapri la Home. Gli ospiti tornano alla stanza. Per gli account con una sola partita in corso il rientro è diretto. Per più partite usa la regia.
- Come ospite genera e conserva in privato il **Codice personale di recupero** dopo aver scelto la squadra, prima di cambiare dispositivo o installare l’app. Nella Home senza sessione usa **Recupera il tuo posto come ospite**. Il codice di 16 caratteri funziona una volta per 48 ore, finché la partita è aperta. Generarne uno nuovo revoca il precedente. Chi possiede il codice può prendere il tuo posto. Il recupero disconnette la sessione precedente.
- Chiudere l’app conserva la sessione. Uscire esplicitamente in sala d’attesa libera il posto e annulla il codice. Durante la partita l’ospite che esce può rientrare solo con un codice già conservato. Per un account registrato usa le credenziali personali.
- L’app richiede una connessione al server. In assenza di rete non conserva copie offline delle carte e non accetta comandi.

## Le tredici prove

| Prova | Chi gioca | Regola adottata nel prototipo |
| --- | --- | --- |
| Domande | Tutti | +3 alla squadra di turno, +2 a un'altra, −1 per risposta errata |
| Parole vietate | Squadra di turno | Chi descrive e tutti gli avversari vedono la carta completa. +1 per successo, −1 per violazione concordata |
| Disegno | Squadra di turno | Solo l'esecutore riceve il soggetto. Il disegno appare sugli altri schermi. +3 per successo |
| [Indovina cosa disegno](docs/DISEGNI.md) | Tutti | La matita traccia un disegno approvato. La prenotazione lo ferma. Punteggio come nelle domande |
| Morphing | Tutti | Una figura cambia ogni secondo. Una prenotazione ferma fotogramma e timer totale. Resta attivo il solo tempo di risposta |
| Lettura delle labbra | Squadra di turno | L’esecutore articola in silenzio una frase. +3 per successo |
| Scova la parola | Tutti | Un indizio e una sola frase nascosta. Ogni passo scopre tutte le occorrenze di una lettera. Punteggio come nelle domande |
| [Indovina la canzone](docs/PROVA_MUSICALE.md) | Tutti | Usa il [controllo remoto Echo](tools/alexa/README.md) sperimentale o i file locali autorizzati. Prenota e scrivi il titolo |
| Ghigliottina | Tutti | Cinque parole collegate; prenota e proponi la soluzione |
| Zoom misterioso | Tutti | Ritagli PNG progressivi, congelati alla prenotazione |
| Mimo | Squadra di turno | Un esecutore diverso dal telefono ufficiale mima un soggetto segreto |
| Indovina chi sono | Tutti | Cinque indizi progressivi, da 5 a 1 punto alla prenotazione |
| Metti in ordine | Tutti contemporaneamente | Quattro elementi, una consegna privata per squadra, +3 se l’ordine è esatto |

**Parole vietate** si gioca a voce. Chi descrive evita anche la risposta e le parole che ne derivano. I compagni vedono il timer. Con **Superata** si attende **OK, superata** da un telefono ufficiale avversario. Con **Salta** si cambia subito carta a tempo in corso, senza punti. Il limite si rinnova ogni turno ed è regolabile da 0 a 10 in entrambe le modalità, con 3 salti iniziali.

Con **Sbagliato** un telefono ufficiale avversario segnala una violazione. Chi descrive sceglie **Accetta errore** o **Rifiuta**. In caso di rifiuto la squadra che ha segnalato può riproporre l’errore o ritirarlo e riprendere la stessa carta. Durante la verifica il tempo resta fermo. Ogni esito concordato cambia carta.

Per le prove con risposta scritta, il telefono ufficiale invia la soluzione. In Scova la parola servono anche accenti e punteggiatura. Nella prova musicale serve un titolo riconosciuto dal sistema e confermato dalle squadre. Negli altri giochi il confronto suggerisce un esito e tollera un piccolo refuso. [Regole e visibilità](docs/PROGETTO_MOSCOGAME.md#6-moduli-iniziali-e-matrici-di-visibilità).

Il gioco alterna le squadre. Un successo fuori turno non sposta la rotazione. Dopo un errore pubblico tutte le squadre confermano **Riprendi**. In **Regole delle prove pubbliche** puoi configurare punti da perdere, riaperture da saltare e fase finale. Le regole della partita si possono personalizzare per ciascuna prova. Una richiesta di pausa congela subito i tempi, richiede più della metà delle squadre e costa un punto alla proponente se respinta. L'annullamento richiede il consenso di tutti. La regia può modificare i profili di visibilità per la prova successiva.

[Schermata del telefono](docs/anteprima/quiz-phone.png) · [Schermata della TV](docs/anteprima/quiz-tv.png)

## Carte e AI

In **Regia → Le mie risorse → Archivio disegni AI** prepara da 1 a 200 disegni. L’elenco parte con le soluzioni coperte. Dopo aver esaminato e approvato almeno una carta di quel lotto, puoi scegliere **Approva le restanti** senza vedere i soggetti. In partita scegli tema, pubblico e difficoltà. Anche con ChatGPT attivo per le altre prove, il disegno proviene unicamente dall’archivio. [Preparazione e regole](docs/DISEGNI.md).

Nei [lotti personaggi](docs/MORPHING.md) la casella **Usa anche fonti alternative** è disattivata per ogni nuovo lotto. La ricerca automatica su Google Immagini richiede autorizzazione e configurazione del server. I volti richiedono sempre la revisione e l’approvazione individuale. Zoom fotografico conserva la ricerca su Wikipedia e Commons.

### Carte da preparare prima di giocare

In **Regia → Le mie risorse** scegli l’archivio. Per parole e canzoni collega ChatGPT personale aggiornato e avvia un lotto da 1 a 200 carte. Puoi mettere in pausa, riprendere o fermare il lotto conservando le schede già pronte. Il server prepara un lotto di parole o canzoni alla volta per account. L’elenco tiene coperte le risposte. Dopo la prima approvazione individuale puoi confermare le altre bozze disponibili in quel momento. Per le parole conferma a parte le schede arrivate in seguito. Per le canzoni puoi includere nella stessa approvazione anche quelle in preparazione. Le bozze musicali ritirate o modificate restano da esaminare singolarmente. La pubblicazione per tutti è riservata agli amministratori abilitati.

- **Archivio parole vietate** genera il soggetto e cinque divieti. In partita si pescano prima le carte approvate, poi quelle del catalogo di base, anche sul tabellone. Durante il turno non parte alcuna generazione. In modalità manuale puoi anche selezionare una carta personale.
- **Archivio canzoni** prepara titolo, artista, anno, genere, difficoltà, cinque indizi e fino a tre curiosità. Puoi variare decenni e difficoltà. Per provare senza audio, scegli la prova dei personaggi e la fonte **Canzoni dagli indizi**. Le curiosità compaiono solo alla soluzione. Per l’ascolto consulta la [guida alle schede musicali](docs/PROVA_MUSICALE.md).
- **Zoom fotografico** propone soggetti misti o accetta un elenco. Puoi preparare fino a 12 bozze alla volta, regolare il punto di zoom e controllare otto fotogrammi. Approva e salva ogni foto singolarmente. Le bozze restano nel browser per il tuo account e si perdono chiudendo la sessione privata. Le carte salvate sono disponibili sul server. Scegline una manualmente oppure abilita sul tabellone le sequenze Zoom personali, comprese quelle PNG importate.

Il catalogo comprende **328 carte originali** (258 preesistenti e 70 per le nuove prove). Le otto sequenze dimostrative sono escluse dalle partite di Morphing. Si possono importare sequenze PNG proprie già preparate. Per la modalità fotografica carica una maschera e un ritratto autorizzati in **Regia → Le mie risorse → Archivio volti e maschere**. Scegli **Morphing → Volti**. Il server prepara tutta la sequenza prima di avviare il tempo. Consulta [Archivio, tempi e penalità](docs/MORPHING.md).

- **Catalogo personale** — In regia aprire **Catalogo carte → Importa JSON**. Esempio di carta giocabile nel formato indicato sotto.
- **ChatGPT personale** — Segui la [guida al collegamento personale](tools/plus/README.md). In **Regia → Le mie risorse → ChatGPT personale** collega il tuo abbonamento e apri **Preferenze e istruzioni**. Per ogni gioco puoi personalizzare le indicazioni iniziali. Scegli difficoltà, pubblico, generazione, tema e tono. La modalità esplicita richiede una platea di soli maggiorenni.
- **Durante la partita** — Scegli **ChatGPT personale** come fonte e modifica il profilo prima della prova. Le preferenze di questa partita restano separate dalle altre. Il modello propone il contenuto, poi lo controlla e può riscriverlo. La seconda chiamata deve restituire la carta completa. La regia mostra il modello o l'eventuale ricorso al catalogo.
- **Riserva** — PostgreSQL contiene le carte iniziali per famiglie. Il Morphing non usa mai carte di riserva. Negli altri giochi, con la riserva attiva il gioco cerca una carta inedita alla difficoltà più vicina se la richiesta fallisce. In musica il catalogo è quello del lettore in uso e la scelta assistita richiede il consenso a inviare titoli e artisti. Le chiavi API a consumo sono escluse dal flusso di gioco.

Nel profilo Ubuntu gestito da te scegli **Collega sul server**. Dal PC con il browser scarica il programma dalla regia e avvialo con Python 3. Autorizza il tuo piano idoneo nella pagina di OpenAI. Il servizio `ai` gestisce le richieste successive anche a PC spento. Ogni organizzatore collega il proprio account. Per tenere le credenziali solo in memoria sul PC resta disponibile il connettore locale .NET 10.json
{"game":"quiz","prompt":"Quante facce ha un cubo?","answer":"Sei","variants":["6"],"explanation":"Un cubo è delimitato da sei quadrati."}
```

## Sviluppo e prove

La soluzione .NET 10 contiene il motore, i servizi delle carte, l'API ASP.NET Core e il programma personale. La PWA usa React, TypeScript e SignalR. Il server serve la compilazione di `web/dist` dalla stessa origine. PostgreSQL 18 conserva utenti, sessioni, carte private, partite e comandi accettati. L'applicazione usa un processo server attivo per database.

```bash
npm --prefix web ci
npm --prefix web run build
dotnet build MoscoGame.slnx -c Release
dotnet run -c Release --no-build --project tests/MoscoGame.Core.Tests
dotnet run -c Release --no-build --project tests/MoscoGame.Cards.Tests
dotnet run -c Release --no-build --project tools/plus -- --self-test
sh firmware/test/run.sh
```

La [pipeline GitHub Actions](.github/workflows/verify.yml) verifica anche PostgreSQL, riavvio, dieci stanze in parallelo, il percorso browser con tre sessioni, contenitori, Android TV e firmware. La guida di [collaudo](docs/COLLAUDO.md) distingue i controlli automatizzati dalle prove sul campo. L'offline completo resta una fase successiva.
