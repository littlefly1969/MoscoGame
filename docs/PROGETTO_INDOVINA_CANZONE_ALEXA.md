# MoscoGame — Indovina la canzone: progetto del modulo Alexa

**Data:** 15 dicembre 2026  
**Stato:** proposta tecnica per revisione; nessuna implementazione autorizzata da questo documento.  
**Riferimento:** [progetto generale v0.5](PROGETTO_MOSCOGAME.md), in particolare §§ 5, 6.4, 6.6 (estensioni), 7 e 9; [TV](../tv/README.md), [esercizio](ESERCIZIO.md).  
**Perimetro confermato dal committente:** due apparati distinti: Fire TV Stick con MoscoGame per il video e un dispositivo Echo/Alexa per il suono. L'eventuale convergenza audio/video sullo stesso apparato è rinviata. Nessun Home Assistant, nessun comando vocale dei giocatori, nessuna implementazione in questa PR.

> Per il modulo disponibile consulta la [guida al lettore locale](PROVA_MUSICALE.md). È disponibile il [controllo remoto Echo sperimentale](../tools/alexa/README.md) sulle tracce autorizzate preparate localmente. Il modulo non esegue ricerche musicali. Amazon Music è disattivato. La proposta originale segue come riferimento storico.

## 1. Obiettivi e decisioni

- Il gioco è una prova pubblica progressiva, come Morphing: tutte le squadre ascoltano lo stesso brano, prenotano, rispondono e concordano l'esito.
- Fire TV Stick mantiene l'APK MoscoGame in primo piano e riceve solo la proiezione pubblica. Il dispositivo Alexa, preferibilmente un Echo senza schermo e dedicato alla stanza, riproduce direttamente l'audio. Non è previsto il passaggio dell'audio sulla TV in questa fase.
- Il backend .NET resta autorità esclusiva su prenotazioni, consensi, timer, punteggi e stato persistente. Il dispositivo musicale non decide le regole.
- Il comando parte dal software, non dal microfono. Il titolo non deve essere annunciato, visualizzato o inviato ai giocatori prima del momento previsto. Un comando non vocale non garantisce una risposta silenziosa di Alexa: requisito bloccante da collaudare.
- La sorgente musicale è astratta. L'adattatore Alexa è candidato sperimentale, non una dipendenza del motore. Un simulatore e, in futuro, sorgenti autorizzate possono implementare lo stesso contratto.
- Prima della riproduzione di contenuti Amazon Music nel quiz è necessaria verifica delle condizioni applicabili e autorizzazione compatibile con tale uso. Non si presume che l'abbonamento personale sia sufficiente.

### 1.1 Confini della prima fase

Titolo della canzone come risposta (artista come disambiguazione e informazione rivelata alla fine); riproduzione dall'inizio; un dispositivo audio attivo per partita; audio solo nell'ambiente fisico; selezione da catalogo curato; controllo play/pause/resume/stop. Proposte iniziali: 30 s di ascolto cumulativo e 12 s di risposta, configurabili come negli altri giochi. Sono valori da tarare, non requisiti confermati.

Fuori perimetro: seek arbitrario, ritornelli, anteprime scaricate, registrazioni dello stream, riproduzione remota sui telefoni, Fire TV come player musicale, Alexa Skill, riconoscimento automatico del parlato, Spotify, modalità offline, commercio o distribuzione pubblica del connettore attivo. Non si aggirano DRM, controlli di accesso, limiti dell'abbonamento o restrizioni del servizio.

## 2. Fattibilità tecnica e vincoli d'uso

Candidato principale: [alexa-remote2](https://github.com/Apollon77/alexa-remote) ([NPM](https://www.npmjs.com/package/alexa-remote2)), che controlla gli apparati tramite i servizi cloud di Alexa, senza Home Assistant. Il README upstream riporta la versione 9.0.0 (13/12/2026), migrazione TypeScript, Node.js >= 22.19. Verificare versione pubblicata e dipendenze al momento del prototipo; fissare versione esatta, lockfile e digest dell'immagine, non usare latest. L'autenticazione dipende da [alexa-cookie2](https://github.com/Apollon77/alexa-cookie) e dai suoi flussi non ufficiali.

Le primitive candidate sono playMusicProvider (ricerca di un brano presso il fornitore), sendSequenceCommand (comando testuale, solo alternativa diagnostica), sendMessage (trasporto pause/play/stop), getPlayerInfo (stato/metadata), getPlayerQueue (diagnostica), getMusicProviders e discovery dei dispositivi. I nomi e la forma dei callback vanno confermati sulle dichiarazioni TypeScript della versione bloccata. Non assumere che tutti i dispositivi espongano posizione, ID del brano, push affidabile o stop indipendente. La risposta HTTP/SDK positiva significa comando accettato, non musica effettivamente udibile. Non esporre un endpoint che accetta arbitrari comandi Alexa.

Il protocollo non è ufficialmente supportato: può cambiare senza preavviso, fallire per regione, login, 2FA, tipologia di abbonamento o firmware. Non si propone di reimplementarlo in C# né di aggirare blocchi Amazon. In caso di rifiuto, sospendere il provider.

Fonti primarie consultate il 15/12/2026:

- [Amazon Music Web API](https://developer.amazon.com/docs/music/landing_home): closed beta.
- [Amazon Music Program Requirements](https://developer.amazon.com/docs/music/requ_AM-Program-Requirements.html), § 2.7: i requisiti del programma vietano l'integrazione dei contenuti in giochi, inclusi quiz.
- [Amazon Music Terms of Use](https://digprjsurvey.amazon.co.uk/csad/help/node/G201380010), aggiornate 30/09/2026, § 3: diritti personali/non commerciali limitati; [fornitore e condizioni per l'Italia](https://digprjsurvey.amazon.co.uk/csad/help/node/G200738950).
- [README alexa-remote2](https://github.com/Apollon77/alexa-remote), [README alexa-cookie2](https://github.com/Apollon77/alexa-cookie).

**Gate legale G0:** ottenere e documentare autorizzazione/valutazione positiva specifica per integrazione, account, territorio e utilizzo previsto, prima di prove con musica del servizio nel gioco e prima di abilitarlo. Due apparati e comando remoto non eliminano i vincoli. Fino a G0: design, simulatore e test con sorgenti autorizzate; connettore Amazon Music disabilitato. La PR documentale non è autorizzazione di Amazon. Non abilitare automaticamente il provider a chi installa MoscoGame.

## 3. Architettura

```mermaid
flowchart LR
  P[Telefoni / ESP32] <-->|HTTPS / WSS| B[API .NET 10 e motore MoscoGame]
  B <-->|PostgreSQL| D[(Partite / catalogo / outbox)]
  B -->|SignalR: vista pubblica| T[Fire TV Stick / APK]
  B <-->|REST privato autenticato| A[Connettore MoscoGame.Alexa]
  A <-->|HTTPS / eventi| C[Cloud Alexa]
  C -->|Audio diretto| E[Echo dedicato]
```

Componenti futuri:

| Componente | Responsabilità |
| --- | --- |
| MoscoGame.Core | MusicModule derivato da ProgressiveModule, stato e regole deterministiche |
| MoscoGame.Api | Orchestratore musicale, outbox transazionale, riconciliazione, lease, autorizzazioni |
| MoscoGame.Cards | Catalogo e validazione delle carte musicali |
| MoscoGame.Alexa | Servizio Node.js/TypeScript isolato, gestione account e dispositivi, adapter alexa-remote2 |
| Web / APK Fire TV | Fasi pubbliche, timer, squadra prenotata, risultato; nessun player Amazon o token |
| Firmware ESP32 | Nessuna modifica prevista: protocollo di prenotazione invariato, verificare nuove fasi |

Due profili di deployment: mock per CI e sviluppo (predefinito), alexa sperimentale esplicitamente abilitato. In futuro integrare sia compose.yaml sia deploy/compose.yaml, mantenendo compatibilità con Apache/Nginx, TLS e profilo locale. Contenitore non root, filesystem read-only salvo archivio protetto e directory temporanee, limiti di risorse, egress HTTPS verso servizi necessari; nessuna porta Alexa pubblicata. Il servizio non è raggiungibile da client web, TV o ESP32. Ingress interno autenticato con credenziale dedicata a rotazione; segreti fuori da Git. Nessun accesso diretto del connettore al DB delle partite.

## 4. Contratto del provider

Contratto logico indipendente dal trasporto (specifica, non codice):

| Operazione | Richiesta/risposta |
| --- | --- |
| ListDevices | accountRef → identificativi opachi, nome, tipo, online, capacità |
| Check | accountRef + deviceRef → authState, readiness, provider disponibile |
| Play | activityId, commandId, deviceRef, query controllata, expectedTrack, generation |
| Pause | stesso contesto identificativo; non alternare tramite toggle |
| Resume | riprende la sessione corrente solo dopo verifica dell'identità del brano |
| Stop | termina la sessione corrente senza interrompere un'altra attività assegnata |
| Status | playbackState, trackIdentity, positionMs nullable, durationMs nullable, observedAt, freshness, eventuale errore |

Proposta HTTP interna versionata: GET /v1/health, GET /v1/accounts/{accountRef}/devices, GET /v1/devices/{deviceRef}/status, POST /v1/commands (azioni ammesse play/pause/resume/stop), GET /v1/commands/{commandId}. Il commandId è idempotente lato adapter: stessa richiesta → stesso esito registrato, payload diverso → 409. Risposta 202 per accettazione asincrona, non conferma di riproduzione. Risultati: pending, accepted, confirmed, failed, uncertain; codici tipizzati AUTH_REQUIRED, OFFLINE, DEVICE_BUSY, TRACK_MISMATCH, UNSUPPORTED, TIMEOUT, RATE_LIMITED, PROVIDER_UNAVAILABLE. Evitare errori upstream grezzi. Health non deve modificare il player.

La prova musicale lega accountRef e deviceRef alla stanza autorizzata e a una singola activityId (identificativo stabile del turno). Una generation crescente per intenzioni audio permette di scartare risultati tardivi. Il lease esclusivo sul deviceRef impedisce due partite simultanee sullo stesso Echo; verificare anche concorrenza per account/abbonamento. L'echo selezionato non deve essere un gruppo multiroom. Nessun endpoint può scegliere un seriale arbitrario dal client pubblico.

## 5. Autenticazione, configurazione e revoca

Il gestore collega il proprio account Amazon con una procedura amministrativa locale, separata dall'app pubblica. Flusso candidato di alexa-cookie2: login interattivo con MFA/CAPTCHA previsti da Amazon, su postazione fidata; eventuale proxy solo loopback, temporaneo, mai dietro il proxy pubblico, chiuso dopo l'operazione. Il proxy può trattare dati sensibili: verificare sorgente e rischio prima di usarlo; non raccogliere password in MoscoGame, non automatizzare MFA o eludere blocchi. Verificare autenticazione Italia, marketplace amazon.it e lingua it-IT con versione scelta; non assumere endpoint regionale fisso.

Conservare soltanto la registrazione necessaria (inclusi eventuali token di refresh, cookie e chiavi) cifrata a riposo, per account, con chiave separata, permessi minimi e aggiornamento atomico. Non includere dati di registrazione nei log, backup non cifrati, DB della partita, browser, SignalR o repository. Un solo flusso di rinnovo per account. Se scaduto, stato AUTH_REQUIRED e login amministrativo esplicito, non retry infinito. Revoca: fermare attività in sicurezza, invalidare registrazione lato Amazon dove possibile, cancellare segreti locali, revocare binding, verificare eventuale revoca dall'account Amazon. Nessuna credenziale Amazon condivisa tra organizzatori non autorizzati.

Regia, se autorizzata dal gestore: mostra solo account alias, nome dispositivo, stato, capacità, scelta dispositivo, test controllato e scollega. Il test non deve essere disponibile durante una prova attiva. I giocatori non possono chiamare il provider. La schermata di pairing TV esistente non cambia.

## 6. Carte e visibilità

Estendere Card con metadati musicali tipizzati: providerKey, trackRef (facoltativo se non disponibile), title, artist, version/edition, language, genre, decade, difficulty, searchPhrase controllata, answerVariants e provenienza/licenza. ID interno non semantico. Il campo Answer conserva il titolo canonico per AnswerMatching; varianti sono titoli realmente equivalenti. Artista da solo non è una risposta corretta. Distinguere cover, live, remaster e omonimi; limitare lunghezze e caratteri, normalizzare dati; deduplicare titolo/artista/versione. Vietare URL, comandi Alexa arbitrari o testo AI non revisionato come query. Import JSON e catalogo come negli altri moduli; eventuale AI può proporre titoli ma non attestare disponibilità o diritti. Non assumere che esista un'API catalogo aperta Amazon.

Il risultato di una ricerca testuale può essere un brano diverso: confrontare ID quando disponibile e metadati titolo/artista/versione prima di aprire la prenotazione. Se non verificabile, fermare ed escludere la carta senza punti, non accettare un brano a caso. Metadati provider e soluzione riservati al server; non inviare trackRef/searchPhrase/coperte/titoli a TV, telefoni, buzzer, endpoint di stato, cache o notifiche. Non esporre un catalogo con soluzione della carta corrente attraverso una regia consultabile dal giocatore. Proiettare soltanto i contenuti compatibili con le regole esistenti di consultazione/verifica; per il primo tentativo non rivelare la soluzione neppure alle avversarie prima della chiusura, per consentire il tentativo successivo. Usare risposta dichiarata e accordo bilaterale come nel modulo progressivo; AnswerMatches non assegna punti da solo e non deve diventare oracolo durante l'ascolto. La soluzione è pubblica a roundEnd/finished dopo chiusura effettiva; annullamento/errore tecnico: non rivelare se la carta è riutilizzabile.

## 7. Regole, timer e macchina a stati

Il motore attuale registra quattro moduli in Engine.cs. ProgressiveModule assegna +3 alla squadra di turno, +2 a un'altra, -1 per errore; torna a ready e richiede Riprendi da tutte le squadre, con eventuale esclusione della squadra errata dalla sola finestra successiva. Confermare questi comportamenti senza duplicarli. Engine.Buzz e SetPhase oggi passano immediatamente a answering e avviano il timer risposta: per musica serve una barriera esterna, specifica del modulo, senza regressioni negli altri giochi.

| Fase logica | Azione e transizione |
| --- | --- |
| PreparingMusic | acquisire lease, verificare autorizzazione, auth, disponibilità e carta; timer e buzz chiusi |
| StartingMusic | inviare Play una sola volta; attendere stato PLAYING coerente con brano richiesto |
| playing | al riscontro positivo aprire finestra e timer totale lato server; stato audio monitorato |
| StoppingForAnswer | al primo buzz valido acquisire squadra e congelare timer totale atomicamente; chiudere finestra, mostrare squadra; inviare Pause; timer risposta ancora fermo |
| answering | solo dopo conferma affidabile di PAUSED avviare timer risposta; scadenza come negli altri moduli |
| verdict | audio fermo; proposta avversaria, accettazione/contestazione esistenti |
| ready | audio fermo; attendere Riprendi unanime e applicare eventuale esclusione |
| ResumingMusic | verificare stesso brano/sessione/posizione se disponibile, inviare Resume; attendere PLAYING; nessun buzz o consumo timer in attesa |
| playing (ripresa) | nuova finestra, tempo residuo; nessun nuovo Play dall'inizio |
| pausa / annullamento | preservare semantica dei consensi esistenti, congelare immediatamente; Pause/Stop secondo esito; eventuale riapertura tramite barriera Resume |
| roundEnd / finished | inviare Stop, chiudere lease dopo conferma; mostrare soluzione; nessun audio successivo automatico |
| suspended / TechnicalHold | congelare; fermare audio e riconciliare stato; niente penalità tecnica o riprese automatiche |

I nomi in PascalCase sono sottofasi proposte, da modellare come stato musicale ortogonale o estensione controllata delle fasi, non come nuove stringhe inviate ai dispositivi legacy senza revisione. Aggiornare AllowedActions, tick/deadline, UI, proiezioni, persistenza e test. Se un voto interviene durante un comando pendente, il nuovo intento di arresto prevale; mai riaprire in base a un callback obsoleto. Se il termine della prova scatta prima del buzz, il server decide come oggi; niente timestamp arbitrari del client. Conservarne window token e revision; l'ESP32 non deve poter prenotare prima di playing.

### 7.1 Limiti temporali reali

Il timer server è autorevole. Alexa è cloud: non si può garantire stop al millisecondo della prenotazione. Un breve audio residuo può dare un vantaggio e non si può cancellare ciò che è stato udito. Mostrare 'Prenotazione acquisita – arresto audio' durante la barriera; non anticipare il timer di risposta. Analogamente l'apertura avviene solo dopo riscontro positivo dell'avvio. Se il brano parte prima della conferma, il ritardo è misurato e non dichiarato nullo. Non sottrarre il ritardo di rete come se fosse tempo di ascolto certo. L'eventuale posizione riferita da Alexa è una stima, non l'orologio autorevole.

Obiettivi proposti per il collaudo: play/resume p95 <= 3 s; buzz→silenzio effettivo p95 <= 500 ms, p99 <= 1 s; conferma pausa entro 2 s; avvio/ripresa timeout 8 s. Questi sono target da validare, non SLA del provider; se non raggiunti il modulo non è accettato per gioco competitivo secondo le regole proposte. Se si volesse accettare una tolleranza maggiore, serve decisione esplicita dell'utente dopo misurazioni. Timeout o stato inattendibile → TechnicalHold; tentativo non valutabile, niente penalità. Polling moderato (es. 0,5–1 s solo durante transizione, backoff con jitter su 429) e push se disponibile; evitare polling aggressivo.

## 8. Persistenza e concorrenza

In Rooms.cs il commit della stanza è transazionale e il motore usa window/revision; non eseguire richieste Amazon dentro una transazione o sotto il lock di stanza. Scrivere insieme allo stato l'intento in outbox (roomId, activityId, deviceRef, generation, commandId, action, desiredState, tentativi e timestamp; segreti esclusi). Un worker applicativo legge intenti committed e li consegna in ordine per dispositivo, con deduplicazione e controllo dell'ultima generation; un evento applicativo autenticato/risultato interno rientra in una nuova transazione e verifica stanza/attività/generation prima di cambiare stato. Nessun doppio punteggio. Il motore resta puro e testabile con clock iniettato.

Un ACK perso non dimostra fallimento: prima di ritentare interrogare lo stato reale, non riprodurre due volte né usare toggle. Se l'azione remota è in corso e non cancellabile, impedire rilascio del lease a una seconda partita; riconciliare e compensare con stop quando necessario. Il fencing è locale, non garantito da Alexa: risultato tardivo può agire sul device; quarantena del device fino a stato stabile. Persistenza lato adapter dei commandId entro retention superiore al periodo retry; non memorizzare indefinitamente dettagli sensibili.

Checkpoint: activityId, desired/observedPlaybackState, providerTrackIdentity, positionMs nullable, timestamp ultimo riscontro, totalTicks/responseTicks già presenti, lease e generation, eventuale motivo di fermo. Nessuna riproduzione automatica al riavvio di backend/adapter. Recovery.cs e sospensione: confrontare brano/sessione/posizione; se non c'è certezza di poter riprendere dallo stesso punto, mantenere fermo tecnico e offrire procedura concordata per annullare/sostituire senza penalità. Non promettere seek o ripresa esatta dopo stop. Preservare punti e consensi già persistiti; niente doppia rotazione. Se un brano finisce spontaneamente durante playing, fermare la prova senza passare alla traccia successiva; valutare fine naturale come scadenza se confermata, altrimenti fermo tecnico.

Watchdog: durante prova attiva verificare heartbeat e identità del brano; in caso di disconnessione o processo non raggiungibile tentare stop mediante componente ancora operativo, bloccare nuove prove e segnalare necessità di fermare Echo manualmente. Amazon può continuare a suonare se Internet è interrotta: non esiste fail-safe locale certo. La regia deve poter dichiarare fermo tecnico e guidare allo stop fisico. Perdita della TV: non proseguire una prova senza tabellone; freeze e stop. Modifiche manuali/altro utente/annuncio Alexa → prova non valida; niente riassegnazione automatica.

## 9. Interfacce e impatti

| File/area attuale | Lavoro futuro |
| --- | --- |
| src/MoscoGame.Core/GameModules.cs, Engine.cs | music, riuso punteggi/consensi, barriere media specifiche |
| Models.cs, RoomProjection.cs, AnswerMatching.cs | metadata e checkpoint, proiezioni per fase, verifica titolo |
| src/MoscoGame.Api/Rooms.cs, Recovery.cs, Realtime.cs, Endpoints.cs, Schema.sql | migrazioni additive, outbox, lease, worker, eventi interni, autorizzazioni, recupero |
| src/MoscoGame.Cards/CardService.cs, CardValidation.cs e pacchetti | validazione/import/catalogo, disponibilità e licenza |
| web/src/Organizer.tsx, api.ts, Room.tsx, Television.tsx, ui.tsx | scelta dispositivo e tempi, fasi, errore tecnico, risultato, capacità; niente player Amazon |
| tv/ | nessuna modifica APK nativa prevista; collaudo Fire OS e D-pad |
| firmware/ | nessuna modifica prevista; test window e prenotazione fisica |
| compose.yaml, deploy/compose.yaml | profilo opzionale, segreti, storage, health e rete privata |
| tests/ | simulatore deterministico, integration/browser/security e collaudo hardware |

La TV mostra genere/decennio se configurati, stato di ascolto, timer generale, squadra prenotata, timer risposta, attesa consensi, punteggi, risultato a chiusura. In caso di ritardo: indicazioni generiche, mai messaggi upstream contenenti titolo. Nessuna UI Amazon su Fire Stick. Il dispositivo Echo va usato solo per audio; non usare un Echo Show se visualizza titolo/copertina. Disabilitare annunci/risposte vocali solo attraverso impostazioni consentite e testate; non presumere che modalità breve sopprima il titolo. Se lo annuncia, stop del test e no-go.

## 10. Piano di lavoro e criteri di accettazione

La realizzazione è successiva alla revisione e non appartiene a questa PR. Sequenza proposta:

1. **G0 — autorizzazione:** verificare condizioni Amazon e diritti, documentare decisione. Se negativa/non ottenuta, mantenere mock e valutare una fonte autorizzata diversa.
2. **G1 — spike isolato autorizzato:** un host, Echo reale, account Italia e Fire Stick separato. Discovery, login/rinnovo/revoca, play di brano specifico, confronto metadati, pause/resume/stop senza annunci; nessuna modifica al gioco fino all'esito. Annotare modello Echo, modello Fire Stick, firmware, abbonamento, regione, versione libreria e rete, senza credenziali.
3. **G2 — contratto e simulatore:** implementare in futuro provider finto con latenza, duplicati, perdita di ACK, errori 401/429/5xx, risposte fuori ordine e brano errato. Nessun segreto o API esterna in CI.
4. **G3 — modulo e orchestrazione:** barriere temporali, regole, outbox, lease, migrazioni e compatibilità storica, test di tutte le fasi.
5. **G4 — UI / deployment / hardening:** regia, TV, proiezioni, profile mock/alexa, logging redatto, segreti, threat model, aggiornamenti, dipendenze e vulnerability scan.
6. **G5 — collaudo in salotto:** telefoni, ESP32, Fire Stick e Echo reali, nessuna voce o copertina rivelatrice; test di latenza, sospensione e guasti. Approvazione utente prima di abilitazione.

| ID | Verifica / esito richiesto |
| --- | --- |
| T01 | Discovery e login con MFA, riavvio e rinnovo; revoca efficace, segreti assenti in log e client |
| T02 | 20 brani autorizzati diversi (inclusi omonimi/versioni): identità corretta, nessun annuncio o titolo sullo schermo, nessuna riproduzione diversa ammessa |
| T03 | Almeno 100 cicli play/buzz/pause/resume/stop distribuiti su rete normale e carica; misurare p50/p95/p99 e max dal buzz accettato al silenzio udibile con traccia di misura autorizzata, oltre a ritardo di conferma; rispettare target § 7.1 |
| T04 | Due buzz quasi simultanei, telefono ed ESP32: una sola squadra assegnata, timer totale congelato al primo comando valido, timer risposta parte soltanto a pausa verificata |
| T05 | Successo, errore, timeout, contestazione, esclusione, Riprendi unanime, pausa respinta/approvata, annullamento e ultima prova: punteggi e rotazione invariati |
| T06 | Ripresa dello stesso brano e punto coerente; se posizione non verificabile o brano cambiato dopo sospensione, hold senza penalità |
| T07 | Riavvio server/adapter a ogni fase, duplicati, ACK persi, timeout, comandi tardivi e disconnessioni: nessun punteggio duplicato, nessun nuovo brano non richiesto, stop o quarantena |
| T08 | Due stanze stesso Echo → seconda respinta; dispositivi diversi → isolamento e verifica dei limiti abbonamento |
| T09 | TV Fire Stick resta visibile e reattiva per tutta la prova, inclusi pairing e riconnessione; Echo indipendente; nessun audio sui telefoni |
| T10 | Accessi da ruoli non ammessi a provider, metadata, device di altra stanza, replay e command injection respinti; log redatti |
| T11 | Fine naturale, playlist/auto-play, annuncio vocale, offline, errore identificazione, perdita TV: stop/hold e segnalazione; niente penalità tecnica |
| T12 | Test di regressione .NET/cards/browser/integration/firmware, build Android, migrazioni e ripristino; moduli non musicali operativi con connettore spento |

Osservabilità: contatori per comando/esito, latenze p50/p95/p99, timeout, stato lease, scadenze auth, hold e mismatch; correlazione tramite activityId/commandId opachi. Report di collaudo con configurazione, risultati e limiti. Nessun titolo, query, cookie, token o seriale completo nei log. I target di latenza sono da confermare e testare, non promesse.

## 11. Decisioni ancora da approvare

- Effettiva autorizzazione Amazon/diritti, compatibilità account e tipo di abbonamento.
- Modello Echo (consigliato senza display), firmware, rete e misurazioni di pausa/ripresa.
- Durate e tolleranze proposte; modalità titolo solo o anche artista; politica concordata di sostituzione carta per errore tecnico.
- Esatta versione upstream, condizioni e sicurezza del login proxy; preferire un metodo ufficiale se disponibile in futuro.
- Fonte/catalogo autorizzato e processo di revisione. Nessun audio Amazon viene scaricato o memorizzato.
- Unificazione futura Fire Stick/Alexa rinviata esplicitamente.

**Decisione finale proposta:** architettura a due apparati, provider astratto e adapter Alexa diretto in sidecar opzionale; server autorevole, barriere di conferma e fermo tecnico. È una specifica di progetto, non prova dell'effettivo funzionamento sul dispositivo del committente. Senza superare G0 e G1 non procedere all'abilitazione del modulo Amazon.
