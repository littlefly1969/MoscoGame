# MoscoGame

[GNU General Public License v3.0](LICENSE) · La licenza si applica al gioco e ai connettori personali. I brani scelti dai giocatori restano soggetti ai diritti dei rispettivi titolari.

Una serata di giochi a squadre con regia, telefoni e schermo condiviso. Il tabellone può guidare la partita in autonomia oppure lasciare la scelta di ogni prova alla regia. Il server conserva la partita, assegna le prenotazioni e mostra a ciascun giocatore soltanto i contenuti consentiti.

**Versione di prova per gruppi privati.** Il repository comprende i sorgenti, il profilo di avvio locale, la verifica automatica e i progetti per Android TV, Fire OS ed ESP32. Con **Solo regia** basta un browser sul telefono o sul computer dell’organizzatore. Gli archivi partono vuoti. Per una prima prova senza account AI puoi importare la [domanda di esempio](#importare-una-carta).

[Progetto e regole](docs/PROGETTO_MOSCOGAME.md) · [Esiti del collaudo e limiti](docs/COLLAUDO.md) · [API, configurazione e sicurezza](docs/ESERCIZIO.md) · [TV](tv/README.md) · [Pulsanti](firmware/README.md) · [ChatGPT personale](tools/plus/README.md)

![Pagina iniziale di MoscoGame](docs/anteprima/home.png)

## Note di aggiornamento

- **Concludi le prove musicali prima di aggiornare**, comprese quelle sospese. L'aggiornamento libera le stanze occupate dai vecchi lettori locali, conserva i loro dati e lascia intatte le assegnazioni Echo. Aggiorna anche il connettore .NET per vedere il nome dell'uscita.
- Prima di aggiornare salva un backup del database PostgreSQL e verifica di poterlo ripristinare.
- Aggiorna insieme gioco, servizio AI e [connettore sul PC](tools/plus/README.md), se lo usi. La pianificazione dei soggetti e il controllo della difficoltà richiedono il connettore aggiornato.
- La [pulizia dei contenuti sul server 180](docs/RESET-CONTENUTI.md) è facoltativa e separata dall’aggiornamento. Solo la conferma esplicita dell’operatore cancella partite e contenuti di **tutti gli account**. Restano account, configurazioni e dispositivi registrati.
- Le preferenze di difficoltà delle partite salvate vengono convertite all'avvio, anche per il tabellone e per **Ripeti prova**. **Tutte** pesca senza preferenze, **Mista** varia il livello della generazione AI e **Come la partita** usa il profilo generale.
- I mazzi iniziali sono stati rimossi. Le installazioni nuove partono con gli archivi vuoti. Le carte personali già salvate restano nel database. In **Carte e archivi** importa un mazzo o collega ChatGPT per i giochi compatibili.
- Per il Morphing si usano solo le foto attive dei Personaggi approvati. Le sequenze importate in passato restano archiviate e sono escluse dalla pesca. Se una scheda aveva più foto, in **Personaggi → Schede approvate** controlla il contatore **Foto da scegliere**. Seleziona la scheda e usa **Aggiungi foto** per indicare il ritratto da usare.
- Le carte importate hanno un limite per account di 5.000 carte e 128 MiB. Il limite complessivo predefinito è 1.024 MiB di contenuti JSONB memorizzati. Puoi regolarlo da 1 a 16.384 MiB con `MOSCO_CARDS_TOTAL_MIB` nell’ambiente di Compose. Se il limite viene superato, il server rifiuta l’intera importazione o modifica senza eliminare carte.

## Installazione su Ubuntu con Docker

Per il server AMD64 seguire la [guida al rilascio dietro Apache e Nginx](deploy/README.md). GitHub Actions prepara l'immagine della piattaforma e la prova con entrambi i proxy. Il profilo server richiede HTTPS pubblico e registrazione su invito. Si può terminare TLS sul proxy di ingresso e successivamente passare da Apache a Nginx diretto mantenendo i container. Il profilo con TLS interno rimane disponibile. Il primo gestore genera sul server il proprio codice di attivazione. Solo chi vuole un account ha bisogno di un invito. Per giocare come ospite basta il codice della partita.

## Requisiti di Indovina la canzone

Per ascoltare un brano servono una TV collegata, un telecomando Echo libero e online, una sessione Amazon valida e un'uscita disponibile. L'audio passa solo da Echo. Se la sessione scade, l'Echo va offline o Amazon cambia il servizio, ripristina il collegamento prima di riprovare. Gli indizi musicali senza audio restano disponibili.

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
2. Prima di creare la partita aprire **Carte e archivi → Importa ed esporta → Importa JSON**. Dare un nome al mazzo, incollare la [carta di esempio](#importare-una-carta) e premere **Approva e importa**. Una nuova installazione parte senza carte. Per questo primo turno basta una domanda. Per più turni servono domande diverse.
3. Tornare in regia, creare una partita e aggiungere due squadre. Per provare con un solo telefono scegliere **Solo regia**, lasciare **Squadre aperte** e passare al punto 5. Per provare con due telefoni lasciare **Telefoni ufficiali** e unirsi alla prima squadra.
4. In un altro profilo browser, entrare con il codice, scegliere un soprannome come ospite e unirsi alla seconda squadra. Il primo componente diventa il telefono ufficiale. Un nuovo accesso allo stesso account sostituisce la sessione precedente. Per collegare la TV aprire [Modalità TV](https://localhost:8443/tv) in una terza sessione. Scegliere **Mostra codice TV**, poi nella regia aprire **Dispositivi** e confermare quel codice.
5. Scegliere **Regia manuale** in **Modalità di gioco**. Selezionare **Domande**, fonte **Carte in archivio**, e premere **Avvia la partita**. Premere **Avvia prova** sul telefono della squadra di turno o in regia con **Solo regia**. Prenotarsi e inviare la risposta dalla regia per conto della squadra oppure dal suo telefono ufficiale. Il server assegna i punti o riapre la prova dopo l’errore.
6. In **Gestisci partita** scegliere **Salva e sospendi**. Dalla regia si può rientrare nella stanza e riprendere la stessa prova.

Per fermare e riavviare i contenitori usare `docker compose stop` e `docker compose start`. I dati risiedono nel volume PostgreSQL. Evitare di cancellare il volume se si vogliono conservare partite e account.

Per [installare MoscoGame TV sul Fire TV Stick e aggiornarlo con il telecomando](tv/README.md#fire-tv-stick-via-internet) bastano Fire OS compatibile e Internet.

**Per TV e pulsanti ESP32** usare un nome DNS con certificato pubblico riconosciuto da entrambi. L'APK standard usa le CA di sistema e l'ESP32 il bundle ESP-IDF. Installare una CA sul telefono non estende la fiducia agli altri dispositivi. Per reti private sono disponibili le procedure di compilazione [TV](tv/README.md) e [ESP32](firmware/README.md) con una CA dedicata.

**Regia → Le mie risorse** raccoglie TV, pulsanti ESP32, telecomando Echo, lettori audio e ChatGPT personale. Per creare, rivedere e gestire le carte apri **Carte e archivi**. Apri **Le mie TV** per registrare lo schermo col primo codice, poi assegnalo alle tue partite in **Dispositivi**. Puoi scollegare e riutilizzare i dispositivi oppure revocarli. La registrazione della TV resta valida fino alla revoca. Silk riceve un cookie di 365 giorni che si rinnova con l’uso. Se cancelli i dati del sito, dovrai ripetere l’abbinamento. Per una TV di passaggio usa l’associazione temporanea da browser.

In **Dispositivi**, registra ogni pulsante una volta e scrivi la credenziale sulla scheda. Selezionalo per assegnarlo alla squadra. Con un pulsante registrato online la prenotazione dal telefono ufficiale è disabilitata. Dopo 25 secondi senza segnale torna disponibile automaticamente. Per le associazioni temporanee precedenti scollega manualmente il pulsante se è scarico o per spostarlo. La chiusura della partita libera automaticamente le schede. La sospensione mantiene le assegnazioni.

**Per giocare con più telefoni** serve un indirizzo HTTPS raggiungibile da tutti, con certificato attendibile anche sui dispositivi. Il QR usa l'indirizzo aperto dalla regia. Su ciascun telefono, `localhost` indica quel telefono. Leggere la [configurazione di rete](docs/ESERCIZIO.md) prima di aprire il servizio in LAN o in cloud.

## Giocare con un solo telefono o con squadre miste

In sala d’attesa scegli chi comanda le prove e chi decide i turni. Le due scelte sono indipendenti e rimangono valide per tutta la partita, anche dopo una sospensione.

- **Solo regia**. Basta il telefono dell’organizzatore. La regia raccoglie a voce le decisioni e preme il comando della squadra interessata, dalle prenotazioni alle conferme avversarie. Per **Metti in ordine** inserisce separatamente la sequenza di ogni squadra. I pulsanti ESP32 restano associati e inattivi.
- **Telefoni ufficiali**. Serve un telefono per squadra. L’esecutore con telefono riceve la carta sul proprio dispositivo. Se gioca senza telefono, o se si indica solo la squadra, usa quello ufficiale della squadra.
- Con **Squadre aperte**, la scelta iniziale, decidete a voce chi esegue la prova. Basta registrare i capisquadra se usate i telefoni ufficiali. In **Solo regia** bastano i nomi delle squadre.
- Con **Formazione definita**, inserisci tutti i giocatori. Il gioco alterna i presenti, capisquadra compresi, dando precedenza a chi ha eseguito meno prove, poi a chi aspetta da più tempo. Per le quattro prove di squadra occorrono due persone presenti per squadra.

Chi ha un telefono entra con QR o codice. Aggiungi gli altri con **Nome senza telefono**. La regia e ciascun caposquadra per la propria squadra possono aggiornare le presenze e cambiare esecutore prima del via.

### Passare il telefono per una prova di squadra

La regia in partita vede gli indizi pubblici, i tempi e i comandi. La soluzione della prova in corso rimane fuori dalla sua schermata anche se l’organizzatore fa parte di una squadra avversaria. Gli archivi dell’account mostrano invece le soluzioni. Chiudi le pagine di gestione prima di prestare il telefono.

1. Se l’esecutore ha un telefono collegato, usa quello. Altrimenti, con **Telefoni ufficiali** usa il telefono della squadra. Con **Solo regia** e un esecutore senza telefono o con **Squadre aperte**, si presta il telefono della regia. Collegare un altro partecipante non trasferisce il comando.
2. Passa il telefono indicato a chi gioca. Con la rotazione, chi è di turno preme **Sono io, sono pronto!**. Con le squadre aperte basta **Avvia prova**. Alla fine del conto alla rovescia si scopre la carta e parte il tempo.
3. Su quello della regia si apre una vista riservata. Per **Disegno**, **Mimo** e **Lettura delle labbra** memorizza il contenuto e premi **Nascondi** prima di restituire il telefono. La carta non si riapre e ricaricare la pagina fa perdere l’accesso. Se la rete cade, attendi la riconnessione.
4. Per **Parole vietate** chi descrive tiene il telefono della regia fino alla fine del turno e registra le decisioni comunicate a voce dagli avversari. Se la carta è su un altro telefono, la regia mantiene i comandi. In **Solo regia** le conferme di tutte le squadre passano sempre dal dispositivo dell’organizzatore.

## Simulare più telefoni sullo stesso PC

1. Accedi in **Regia** e prepara i mazzi per le prove che vuoi simulare in **Carte e archivi**. Poi scegli **Simula una partita**. Funziona anche in una finestra in incognito.
2. Scegli da 2 a 6 squadre, da 1 a 4 giocatori per squadra e da 0 a 2 TV simulate. Puoi cambiare i nomi e variare il numero di giocatori di ogni squadra. Il primo di ciascuna parte come telefono ufficiale.
3. Premi **Avvia simulazione**. Dal riquadro **Regia** scegli il tabellone o la regia manuale. Agisci in ciascun telefono per confermare, prenotarti, rispondere o votare.
4. Usa le icone del riquadro per ingrandirlo, aprirlo in una finestra separata oppure disconnettere e riconnettere la postazione. Per riprendere la prova vai in **Regia → Mostra → Collaudi**.

Ogni finestra aperta dal pannello conserva il proprio ruolo anche dopo un aggiornamento. Aprire due volte lo stesso riquadro mostra lo stesso giocatore. Per giocatori diversi scegli riquadri diversi. Tutte le finestre richiedono la sessione dell’organizzatore. Tieni il pannello sul tuo PC perché include anche le carte private.

Per usare il televisore, apri [Modalità TV](https://moscogame.littlefly.it/tv) in Silk o avvia MoscoGame TV. Dopo **Avvia simulazione** premi **TV reale**. Se lo schermo è salvato, scegli **Le mie TV → Assegna TV**. Per un solo test scegli **Mostra codice TV** sul televisore e inserisci il codice in **Associazione TV temporanea**. Puoi tenere le TV simulate oppure impostarle a zero. Il televisore mostra solo il tabellone pubblico. Per liberare una TV registrata scegli **Rimuovi dalla partita**.

La simulazione comprende **tutte le prove**, anche **Indovina la canzone**. Tieni aperta una TV reale o simulata e autorizza la [riproduzione reale della musica](docs/PROVA_MUSICALE.md#musica-in-simulazione) prima di avviare questa prova.

Ogni organizzatore può tenere aperte due simulazioni oltre alle 20 partite reali. Puoi sospendere, terminare o eliminare il collaudo dalla regia. I telefoni e le TV del pannello funzionano senza codici d’ingresso o pulsanti fisici. Se scegli la generazione con IA, la richiesta è reale e può consumare credito.

## Tabellone automatico

1. Scegli come si vince, a giri o a punti, e assegna un peso alle prove. A giri, ogni squadra ha un turno per giro. A punti, indica il traguardo, per esempio 20. Il server termina la prova in corso prima di confrontare i punteggi. Se nel frattempo una penalità riporta tutti sotto soglia, la partita prosegue. La regola vale anche in regia manuale.
2. Scegli la fonte, i mazzi e la difficoltà. Prepara abbastanza carte, in particolare per il Morphing. A punti la durata della partita dipende dai risultati e possono servire altre carte durante il gioco.
3. Premi **Avvia il tabellone**. Nelle prove pubbliche il caposquadra di turno dà il via. Nelle prove a carta segreta lo dà chi esegue la prova. Con **Solo regia** il telefono dell’organizzatore sostituisce quelli ufficiali. Se selezioni la conferma di tutte le squadre, anche gli altri capisquadra devono dichiararsi pronti. Il conto alla rovescia parte all’ultimo consenso. La regia può forzare l’avvio dopo il via della squadra di turno.
4. A fine turno compare l’esito. Se scade il tempo, su TV e telefoni compare **Tempo della prova scaduto** con la soluzione. Nel Morphing vedi il volto e il nome, con i crediti consultabili a parte. A fine partita segue la proclamazione del primo classificato o dei vincitori a pari merito. Con **Termina partita** anticipi la chiusura e vale la classifica di quel momento.

Nelle partite a giri il server salva un calendario privato. Arrotonda le quote complessive con il metodo dei maggiori resti e distribuisce i turni residui tra squadre, con scarto massimo di uno per tipo di prova. Cerca di distanziare le ripetizioni rispettando le quote. Ogni prova comune conta per la squadra di turno anche se i punti vanno ad altri. Un annullamento conserva il turno e compensa i punti. Se manca una risorsa o la generazione fallisce, il tabellone si ferma sulla prova prevista senza consumare il turno. Ripristina la risorsa e premi **Riprova** da un telefono ufficiale o dalla regia.

La coda di preparazione contiene una sola prova futura per stanza. Le carte restano sul server fino al via. In Parole vietate si gioca fino allo scadere del tempo o all’esaurimento delle carte disponibili. Alla scadenza si mostra al massimo la carta precedente risolta o passata. Il server lascia nei mazzi selezionati almeno una carta per ciascun turno successivo previsto di Parole vietate.

Se il server si riavvia durante il conto alla rovescia, il conteggio riparte per intero. Una prova in corso viene sospesa per conservare i tempi. Nel tabellone, dopo un fermo tecnico del server, un telefono ufficiale può riprendere la prova. Per la musica e per una sospensione volontaria interviene la regia.

## Telefono e recupero

Apri MoscoGame via HTTPS e scegli **Installa MoscoGame**. Su iPhone usa Safari, Condividi e Aggiungi alla schermata Home. Durante il gioco apri **Menu partita** per classifica, storico, ruoli e richieste di pausa o annullamento. I voti e le azioni urgenti restano nella schermata principale.

**Mantieni schermo acceso** è attivo per impostazione predefinita sui telefoni. Puoi disattivarlo in sala d’attesa o dal **Menu partita**. La scelta resta nel browser. Su HTTPS, finché la partita è in primo piano, MoscoGame chiede al dispositivo di mantenere acceso lo schermo anche nelle pause. Al rientro ripete la richiesta. All’uscita o a fine partita la rilascia. Il browser o il risparmio energetico possono impedirlo. In quel caso controlla l’avviso nel menu e usa il pulsante per riprovare, se disponibile.

- Con la sessione valida riapri la Home. Gli ospiti tornano alla stanza. Per gli account con una sola partita in corso il rientro è diretto. Per più partite usa la regia.
- Come ospite genera e conserva in privato il **Codice personale di recupero** dopo aver scelto la squadra, prima di cambiare dispositivo o installare l’app. Nella Home senza sessione usa **Recupera il tuo posto come ospite**. Il codice di 16 caratteri funziona una volta per 48 ore, finché la partita è aperta. Generarne uno nuovo revoca il precedente. Chi possiede il codice può prendere il tuo posto. Il recupero disconnette la sessione precedente.
- Chiudere l’app conserva la sessione. Uscire esplicitamente in sala d’attesa libera il posto e annulla il codice. Durante la partita l’ospite che esce può rientrare solo con un codice già conservato. Per un account registrato usa le credenziali personali.
- L’app richiede una connessione al server. In assenza di rete non conserva copie offline delle carte e non accetta comandi.

### Configurazione delle prove

In **Regia → Configurazione del gioco** scegli i tempi, le regole del tabellone, i punteggi, le penalità e le regole di visualizzazione per ogni prova. Salva prima di creare la partita o la simulazione. Ogni stanza conserva le impostazioni che aveva alla creazione. Quando scegli una prova, indica solo fonte, carte, difficoltà e le eventuali opzioni necessarie per giocare.

- **Richiedi conferma avversaria** è attivo in partenza. Nelle quattro prove a voce basta un caposquadra avversario per convalidare il punto. Se disattivi la conferma, il comando **Indovinato** assegna direttamente i punti.
- **Conferma disponibilità** permette di attendere la sola squadra di turno o tutte le squadre sul tabellone.
- **Difficoltà** è una preferenza per ciascuna prova. Per esempio, con Facile – Media le carte difficili vengono dopo quelle facili e medie. A parità di livello la scelta è casuale. I filtri su mazzi, categoria e pubblico restano attivi. Puoi classificare le carte importate da Gestisci mazzi.
- In **Carte e archivi** scegli una difficoltà specifica oppure **Mista** con percentuali personalizzabili. Il server orienta i gruppi successivi verso i livelli mancanti, completa i gruppi parziali e mantiene la difficoltà quando rigenera una singola carta. Per i volti le tre fasce corrispondono ai livelli 1–2, 3 e 4–5.
- Per la **generazione AI** puoi ereditare la difficoltà e il pubblico della partita oppure personalizzarli, indicando tema, periodo, esclusioni e istruzioni. Il tema della prova si aggiunge a quello generale. **Mista** in partita estrae un livello per turno con probabilità 40% facile, 45% media e 15% difficile. I nuovi tentativi dello stesso turno mantengono il livello estratto. **Come la partita** eredita la preferenza generale.
- I salti di **Parole vietate** cambiano carta. Le finestre di prenotazione da saltare sono una penalità dopo un errore. Nel Morphing il finale si aggiunge alla trasformazione. Nelle altre prove è compreso nella durata.
- **Indovina la canzone dagli indizi** usa le schede musicali approvate senza accendere il lettore. Le due prove musicali condividono l’archivio e lo storico dei brani.

## Le tredici prove

| Prova | Chi gioca | Regola predefinita |
| --- | --- | --- |
| Domande | Tutti | +3 alla squadra di turno, +2 a un'altra, −1 per risposta errata |
| Parole vietate | Squadra di turno | Carta completa per chi descrive e per i capisquadra avversari. +1 per successo, −1 per violazione concordata |
| Disegno | Squadra di turno | Carta e penna oppure un telefono come foglio. Chi disegna segnala la risposta corretta. +3 con una conferma avversaria |
| [Indovina cosa disegno](docs/DISEGNI.md) | Tutti | La matita traccia un disegno approvato. La prenotazione lo ferma. Punteggio come nelle domande |
| Morphing | Tutti | La maschera si trasforma nella foto di un personaggio, un fotogramma al secondo. Una prenotazione ferma fotogramma e timer totale. Resta attivo il solo tempo di risposta |
| Lettura delle labbra | Squadra di turno | L’esecutore articola in silenzio una frase. +3 per successo |
| Scova la parola | Tutti | Un indizio e una sola frase nascosta. Ogni passo scopre tutte le occorrenze di una lettera. Punteggio come nelle domande |
| [Indovina la canzone](docs/PROVA_MUSICALE.md) | Tutti | Usa il [controllo remoto Echo](tools/alexa/README.md) sperimentale con Amazon Music. Prenota e scrivi o detta il titolo |
| Ghigliottina | Tutti | Cinque parole collegate; prenota e proponi la soluzione |
| Mimo | Squadra di turno | Un giocatore mima un soggetto segreto |
| Indovina chi sono | Tutti | Cinque indizi progressivi, da 5 a 1 punto alla prenotazione |
| Indovina la canzone dagli indizi | Tutti | Cinque indizi senza audio, da 5 a 1 punto. Rispondi con il titolo |
| Metti in ordine | Tutti contemporaneamente | Quattro elementi, una consegna privata per squadra, +3 se l’ordine è esatto |

### Avvio delle prove di squadra

In **Parole vietate**, **Disegno**, **Mimo** e **Lettura delle labbra** la squadra indovina a voce. [Chi esegue la prova](#passare-il-telefono-per-una-prova-di-squadra) dà il via una sola volta e preme **Indovinato** quando sente la risposta giusta. Il tempo si ferma per la verifica. In Disegno, Mimo e Lettura delle labbra i capisquadra avversari scoprono la soluzione solo per il verdetto. Se rifiutano, riprende la stessa carta con il tempo residuo.

### Disegno

Il disegnatore può usare un telefono condiviso. Prima di **Avvia**, il disegnatore sceglie il supporto per quel turno.

- **Carta e penna** per disegnare dal vivo.
- **Telefono** di un partecipante di qualsiasi squadra, esclusi i telefoni ufficiali e quello che comanda in **Solo regia**. Il telefono scelto diventa il foglio e i tratti compaiono anche sulla TV. Se il disegnatore sceglie il proprio telefono, il primo tratto nasconde il soggetto.

Durante il disegno solo chi disegna vede il soggetto. La conferma vale 3 punti. Se il tempo finisce senza una segnalazione, la prova si chiude senza punti.

### Parole vietate

Chi descrive evita anche la risposta e le parole che ne derivano. I compagni vedono il timer. In **Configurazione del gioco → Parole vietate → Chi vede la carta durante la prova** scegli **Solo capisquadra avversari** (predefinito), **Nessun avversario** o **Tutti gli avversari**. Con **Salta** si cambia subito carta a tempo in corso, senza punti. Il limite si rinnova ogni turno ed è regolabile da 0 a 10, con 3 salti iniziali.

Con **Sbagliato** un telefono ufficiale avversario segnala una violazione. Chi descrive sceglie **Accetta errore** o **Rifiuta**. In caso di rifiuto la squadra che ha segnalato può riproporre l’errore o ritirarlo e riprendere la stessa carta. Durante la verifica il tempo resta fermo. Ogni esito concordato cambia carta.

### Risposta e ripresa automatica

In **Domande**, **Indovina cosa disegno**, **Scova la parola**, **Morphing**, **Ghigliottina**, **Indovina chi sono** e **Indovina la canzone** vale la stessa procedura.

1. Prenotati dal telefono ufficiale o dal pulsante associato. Si fermano il tempo della prova e la progressione di immagini, indizi o audio. Sul telefono ufficiale parte il tempo per rispondere. Puoi scrivere oppure scegliere **Rispondi con Alexa** se la [Skill italiana in modalità sviluppatore](tools/alexa-skill/README.md) è collegata. Controlla il testo e premi **Conferma risposta** prima dello scadere del tempo.
2. Il server confronta la risposta con la soluzione e le varianti ammesse. In **Scova la parola** valgono anche accenti e punteggiatura. Per la musica contano le [regole del titolo](docs/PROVA_MUSICALE.md).
3. Se la risposta è giusta, il server assegna subito i punti e chiude la prova. Se è sbagliata o scade il tempo di risposta, applica la penalità e mostra l’esito per 1,5 secondi, senza rivelare il tentativo o la soluzione. La prova riprende da sola dal punto in cui si era fermata. Per la musica il timer attende il segnale di ripresa del lettore.

**Metti in ordine** mantiene gli invii simultanei e la correzione automatica alla chiusura. **Disegno** eseguito da un giocatore, **Mimo**, **Lettura delle labbra** e **Parole vietate** mantengono le conferme tra squadre.

### Ripeti prova

Se il server ha rifiutato una risposta valida, l’organizzatore può scegliere **Correggi esito** e confermare la squadra indicata. La correzione è disponibile solo per l’ultimo errore, prima di una nuova prenotazione e della chiusura della prova. Non si può correggere una risposta scaduta. Il server restituisce l’eventuale penalità, assegna i punti previsti al momento della risposta, registra **Corretta dalla regia** e chiude la prova. Il testo scartato resta nascosto. Senza intervento la prova riparte automaticamente.

Nel riepilogo di una prova valutata dal server, prima del turno successivo, la regia può premere **Ripeti prova**. La regia sceglie così lo stesso gioco per il turno successivo. Si pesca una nuova carta dalla stessa fonte e la rotazione passa alla squadra successiva. Tutte le squadre possono partecipare e i punti precedenti restano acquisiti. Sul tabellone la scelta sostituisce la prova prevista per quel turno e i telefoni ufficiali confermano di nuovo la partenza. Per i mazzi servono carte sufficienti anche per i turni già programmati. Il comando resta disponibile finché il riepilogo è aperto e la partita è in corso.

Il gioco alterna le squadre. Un successo fuori turno non sposta la rotazione. In **Regole delle prove** puoi configurare punti da perdere, riaperture da saltare e fase finale. Le regole della partita si possono personalizzare per ciascuna prova. Una richiesta di pausa congela subito i tempi, richiede più della metà delle squadre e costa un punto alla proponente se respinta. L'annullamento richiede il consenso di tutti. La regia può modificare i profili di visibilità per la prova successiva.

[Schermata del telefono](docs/anteprima/quiz-phone.png) · [Schermata della TV](docs/anteprima/quiz-tv.png)

## Carte e archivi

Apri **Regia → Carte e archivi** (`/archivi`). Una nuova installazione ha gli archivi vuoti. Dopo un aggiornamento trovi le tue carte, i lotti e le approvazioni precedenti. Il server elimina le sole carte iniziali fornite con le vecchie versioni. Consulta la [procedura di aggiornamento](docs/ESERCIZIO.md#aggiornare-gli-archivi).

1. In **Panoramica** controlla per gioco quante carte puoi usare, quante sono in preparazione e quante attendono la revisione. Il totale disponibile include le carte condivise con te.
2. In **Configurazione AI** collega il tuo piano. In **Generazione** scegli il gioco e [aggiungi i lotti alla coda](#coda-di-generazione).
3. In **Generazione** usa [Approva tutte](#approvazione-rapida) oppure apri **Rivedi carte** per controllare le bozze singolarmente. In **Gestione mazzi** organizza le carte e verifica quali sono disponibili. Gli elenchi di generazione, revisione e gestione mostrano direttamente le soluzioni, compresi i nomi dei personaggi e i titoli con gli artisti. Per caricare materiale tuo usa **Importa ed esporta** o l’archivio delle immagini.
4. In partita scegli la fonte per ogni prova. **Carte in archivio** usa le carte disponibili nei mazzi scelti. Senza restrizioni sono ammessi tutti i mazzi accessibili per quella fonte. **AI dinamica · ChatGPT** richiede la generazione per la prova imminente. Un errore lascia la prova in attesa, anche se esistono altre carte.

| Gioco | Da dove vengono le carte | AI in partita |
| --- | --- | --- |
| Domande, Disegno, Lettura delle labbra, Scova la parola, Ghigliottina, Mimo, Metti in ordine | Lotti testuali approvati o carte importate | Sì |
| Indovina chi sono | Carte a cinque indizi, schede di personaggi approvate | Sì, per le carte testuali dei personaggi |
| Parole vietate | Soggetto e cinque divieti, da lotti approvati o importazione JSON. Prevedi più carte per turno per successi, violazioni e salti | No |
| Indovina la canzone dagli indizi | Schede musicali approvate | No |
| [Indovina cosa disegno](docs/DISEGNI.md) | Disegni AI preparati e approvati in archivio | No |
| [Morphing](docs/MORPHING.md) | Maschera con il cappuccio rosso e foto attive dei Personaggi approvati | No |
| [Indovina la canzone](docs/PROVA_MUSICALE.md) | Schede musicali approvate | Sì, per proporre titolo e artista per Echo |

### Coda di generazione

Per **Indovina chi sono** e **Morphing** crea un solo lotto in **Personaggi**. Controlla gli indizi, verifica l’immagine e conferma i diritti. La scheda approvata con foto attiva vale per entrambi i giochi. Le carte con soli indizi restano utilizzabili e puoi ancora rivedere i vecchi lotti. Per i brani scegli **Generazione → Canzoni**.

1. Scegli da **1 a 1.000 carte** per lotto, con 100 come valore iniziale. Il paese di riferimento è l’Italia. Indica pubblico, tema e visibilità dopo l’approvazione. I gestori abilitati possono condividere le carte con tutte le regie.
2. Scegli una difficoltà fissa oppure **Mista**. Le percentuali iniziali sono 40% facile, 45% media e 15% difficile. Puoi cambiarle purché sommino a 100. Per 20 carte corrispondono a 8 facili, 9 medie e 3 difficili. Per le quantità frazionarie il server assegna i posti residui ai resti maggiori.
3. Premi **Aggiungi alla coda**. Puoi inserire altri lotti dello stesso gioco o di giochi diversi. In **Coda di generazione** il server ne prepara uno alla volta per organizzatore. Puoi chiudere la regia. Con il connettore locale, lascia il PC acceso e il programma aperto.
4. Usa **Su**, **Giù**, **Modifica** ed **Elimina** per i lotti ancora da avviare. **Duplica** aggiunge un nuovo lotto con le stesse impostazioni. **Pausa lotto** lascia proseguire gli altri. **Pausa coda** sospende l’intera sequenza. **Ferma e conserva le carte** e **Ferma tutta la coda** chiudono definitivamente i lavori interessati conservando i risultati. **Ferma tutta la coda** include i lotti parziali anche delle serie precedenti. Una richiesta già inviata può consumare il piano.

Con il [connettore aggiornato](tools/plus/README.md#pianificazione-dei-lotti) il modello sceglie insieme soggetti e indizi. Il server può inviare fino a 2.000 sintesi da escludere, comprese le risposte. Il revisore stima la difficoltà rispetto al pubblico senza conoscere il livello richiesto. Generazione, revisione e sostituzioni consumano la disponibilità del piano. Le richieste di partita hanno precedenza alla fine della chiamata in corso.

In **Domande**, il tema **Cultura generale** privilegia fatti verificabili di ambiti diversi. Per includere enigmi, calcoli o problemi di logica, chiedili nel tema o nelle istruzioni.

In **Ghigliottina** vengono proposte fino a 12 carte per gruppo. Il revisore può confermare, correggere o scartare ogni carta. Con 100 carte a difficoltà mista e percentuali predefinite, il traguardo è di 40 facili, 45 medie e 15 difficili. Una carta può entrare nel livello stimato finché ci sono posti. La difficoltà fissa rimane vincolante.

In **Coda di generazione** espandi i conteggi del lotto per vedere gruppi, modello, ragionamento se comunicato e motivi di scarto. Le correzioni sono comprese nelle proposte. I dati partono dal primo gruppo elaborato con la nuova versione. Un’interruzione senza proposte leggibili non aumenta il conteggio delle carte.

Dopo due gruppi vuoti la regia riduce la dimensione delle richieste. Se mancano poche carte può chiedere alcune alternative. Dopo cinque tentativi consecutivi senza progressi il lotto testuale o musicale diventa **Parziale** e passa al successivo. Per volti e disegni il limite è tre. **Riprendi lotto** conserva carte e approvazioni e calcola i posti ancora disponibili. I problemi di connessione, accesso o quota seguono le regole della coda.

Per un problema di rete o di quota controlla **Nuovo tentativo previsto**. Se manca l’accesso, verifica il collegamento in **Configurazione AI** e premi **Riprendi coda**.

### Approvazione rapida

Ogni nuova carta nasce in bozza. Quando premi **Aggiungi alla coda**, il modulo si chiude e lascia visibili l’avanzamento e **Approva tutte (N)**. Il pulsante approva in un clic le N carte idonee già generate, anche con lotti in corso o in pausa. Le carte aggiunte dopo il conteggio restano in bozza. Per modificare o scartare singole carte, apri **Rivedi carte**.

In **Panoramica** e **Coda di generazione** il conteggio comprende tutti i tuoi lotti di tutti i giochi. In **Generazione** e **Gestione mazzi** il pulsante riguarda tutti i lotti del gioco scelto, indipendentemente dai filtri della griglia. Puoi estendere l’approvazione a **Tutti i giochi**. Le schede con foto richiedono sempre la scelta manuale del ritratto e la conferma dei diritti in **Personaggi**.

Il pulsante applica la modalità **Automatica** descritta sotto. Segnala quante carte diventeranno visibili ad altre regie, quante contengono avvisi e quante richiedono un controllo individuale. Una modifica alle bozze già conteggiate può richiedere un nuovo clic dopo l’aggiornamento.

### Approvazione a fine coda

Per una selezione più dettagliata puoi aspettare che tutti i lotti della stessa coda siano completati, parziali o fermati.

In **Coda di generazione → Cronologia** scegli la **Coda conclusa** e apri **Opzioni di approvazione e segnalazioni**. Con **Applica a** seleziona tutta la coda o un lotto. Il riepilogo mostra carte richieste, generate, approvate, in bozza e segnalate. In **Segnalazioni** leggi i motivi e seleziona la soluzione per passare alla singola carta.

| Scelta | Effetto dopo la conferma |
| --- | --- |
| Manuale | Lascia le bozze invariate. Apri **Rivedi bozze** e approva una carta alla volta. |
| Automatica | Approva tutte le bozze idonee, comprese quelle con espressioni di incertezza o senza conferma del brano su Amazon Music. |
| Selettiva | Approva le bozze idonee prive di segnalazioni e lascia le altre alla revisione manuale. |

In modalità manuale o selettiva usa **Verifica su Amazon Music** nel lotto musicale. Si apre la revisione dei brani da verificare. Puoi controllarli senza avviare l’audio se il catalogo è configurato, oppure cercarli su Amazon Music e confermare personalmente il risultato. La conferma del brano lascia la carta in bozza fino all’approvazione. Dopo la verifica aggiorna il riepilogo.

La scelta vale solo per i risultati esaminati. Se cambiano, premi **Aggiorna riepilogo**. Le carte modificate in bozza, ritirate o rigenerate e i disegni dei lotti fermati richiedono una decisione individuale. I controlli di validità, duplicati e permessi restano attivi. Per i [personaggi con foto](docs/MORPHING.md#preparare-un-lotto-di-personaggi) scegli e verifica sempre il ritratto e conferma i diritti. La ricerca di espressioni dubbie non verifica i fatti. Controlla le risposte prima di usare il mazzo.

Per rimuovere un lotto testuale, musicale o di disegni concluso, parziale o fermato senza approvazioni, selezionalo nel filtro **Lotto** e premi **Elimina lotto**. La conferma elimina definitivamente anche le bozze escluse dai filtri. Termina prima gli eventuali ridisegni.

### Griglia delle carte

In **Gestione mazzi** cerca e filtra le carte, ordina le colonne dal PC e scegli 25, 50 o 100 righe per pagina. Un clic seleziona la riga, Maiusc e clic estende la selezione a un intervallo. Puoi selezionare la pagina o tutte le carte filtrate. La selezione resta cambiando pagina e si azzera cambiando filtro. In **Rivedi carte** scegli la riga da aprire o scorri con **Precedente** e **Successiva**.

### Statistiche delle carte

Per le carte d’archivio usate nelle partite reali il server registra gli esiti a turno concluso, il tempo di gioco e gli indizi mostrati dove previsti. In **Parole vietate** conta separatamente ogni carta, anche se saltata. Le simulazioni e i turni annullati sono esclusi. Le [statistiche aggregate](docs/ESERCIZIO.md#statistiche-delle-carte) non modificano la difficoltà impostata.

### Guidare le prossime prove

Segui la [guida al collegamento personale](tools/plus/README.md). Con **Collega sul server** il servizio può lavorare anche a PC spento. Se usi il connettore locale, tienilo aperto. In entrambi i casi la generazione e la verifica consumano la disponibilità del piano personale.

Per esempio, imposta «Italia» come tema generale, scegli **Domande** con **AI dinamica · ChatGPT** e aggiungi «Solo cucina regionale, niente date». Nel tabellone apri **Guida le prossime prove AI**, scegli il profilo della partita o un singolo gioco e premi **Applica alle prossime prove**. Salva ogni sezione separatamente. La carta già in gioco resta invariata.

### Importare una carta

In **Carte e archivi → Importa ed esporta → Importa JSON** indica il nome del mazzo. Carica un file o incolla una carta come questa, poi premi **Approva e importa**. Puoi anche importare un elenco di massimo 100 carte dello stesso gioco entro 900 KiB. I file esportati contengono le soluzioni.

```json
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
