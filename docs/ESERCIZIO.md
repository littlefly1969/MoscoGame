# Portare MoscoGame su una rete di prova

## Istanza privata

Il profilo Compose è destinato a un computer di prova. Il contenitore del gioco esegue Kestrel con un utente senza privilegi. PostgreSQL ascolta sul loopback condiviso fra i due contenitori. L'account applicativo può creare le tabelle nel database dedicato e non ha privilegi di superutente. Il comando iniziale genera password distinte. La creazione del ruolo avviene solo su un volume nuovo. Lo schema iniziale è in [Schema.sql](../src/MoscoGame.Api/Schema.sql).

Per una LAN o un host cloud controllato, usare un nome DNS raggiungibile dai dispositivi e un certificato per quel nome. Nel file locale `.env` impostare `GAME_HOST` al nome senza protocollo o porta, `BIND_ADDRESS` all'indirizzo dell'interfaccia privata e `PFX_PASSWORD` alla password effettiva del PFX. Montare il proprio PFX in `certs/game.pfx`. Aprire il servizio soltanto ai dispositivi del gruppo. Collegare la regia con lo stesso indirizzo usato dagli altri dispositivi, ad esempio `https://gioco.example.org:8443`. Verificare anche la connessione WSS a `/hub`. Il codice TV è distinto dall'invito dei giocatori.

Per un'installazione gestita si può usare direttamente l'immagine del [Dockerfile](../Dockerfile). Configurare il certificato Kestrel, `AllowedHosts` e `ConnectionStrings__Postgres` con i segreti della piattaforma. Se il database è remoto, impostare `SSL Mode=VerifyFull` nella stringa di connessione e distribuire la CA appropriata. Il server verifica l'origine e richiede HTTPS. Il profilo standard usa TLS fino a Kestrel. Il [profilo con TLS sul proxy](../deploy/README.md) abilita esplicitamente `MOSCO_TRUST_PROXY_HTTPS=true` e accetta il protocollo inoltrato solo da un indirizzo autorizzato con un solo hop. Il tratto interno su LAN in chiaro è transitorio e richiede una rete fidata. Verificare HSTS sul dominio finale.

Nel profilo locale la registrazione è aperta a chi raggiunge l'istanza. Il [profilo di rilascio Ubuntu](../deploy/README.md) imposta `MOSCO_INVITE_ONLY=true`. `GET /api/registration` indica la modalità. I gestori generano gli inviti e revocano quelli ancora in attesa tramite `POST /api/invites` e `POST /api/invites/revoke`. Il database conserva il digest e la scadenza. La registrazione consuma l'invito e crea l'account nella stessa transazione. Prima dell'uso su Internet limitare l'accesso, definire il recupero degli account e la MFA per i gestori, centralizzare segreti, log e allarmi, predisporre backup cifrati con prova di ripristino, verificare gli aggiornamenti dello schema e collaudare la politica di conservazione dei dati. Non pubblicare file di configurazione, profili OAuth, dump, token o registri di collaudo.

## Configurazione AI

Il [servizio personale](../tools/plus/README.md) del profilo Ubuntu accetta chiamate dal gioco tramite il socket Unix configurato in `MOSCO_PLAN_SOCKET`. L’identificativo deriva dall’account autenticato e da un riferimento casuale in PostgreSQL. Il client non sceglie l’organizzatore. Il servizio verifica il token di identità e rifiuta il riuso dello stesso identificativo di soggetto o registrazione OAuth fra due profili server. Il rinnovo viene serializzato per profilo e salvato prima della generazione. La regia ricontrolla il collegamento prima di usare la carta. Se il piano non è disponibile, la generazione si ferma e la regia riceve un errore. Non esiste un account OpenAI comune.

Il [connettore locale](../tools/plus/README.md) usa Sign in with ChatGPT per l’account dell’organizzatore. L’accesso e la chiamata al modello avvengono sul computer che avvia il connettore. La regia riceve solo il nome del modello e il risultato rivisto. I token OpenAI rimangono in memoria sul computer locale. Il server conserva l’impronta del codice di collegamento. Verificare sempre dominio e utente prima di consentire l'uso del piano.

Il piano personale copre [pianificazione dei lotti](../tools/plus/README.md#pianificazione-dei-lotti), generazione, revisione e sostituzioni. Aggiorna il gioco e il servizio AI insieme. Se usi il PC, aggiorna e riavvia anche il connettore locale. Un connettore precedente può ancora funzionare con il protocollo 2 senza offrire la pianificazione. Il server rifiuta il provider `api`. Le vecchie impostazioni `MOSCO_AI_*` non sono più utilizzate. Non inserire dati personali o credenziali nei campi di gioco.

## Aggiornare gli archivi

1. Prima di aggiornare salva un backup di PostgreSQL, della configurazione e delle chiavi usate dall'installazione. Segui la [procedura di rilascio](../deploy/README.md) conservando i volumi esistenti. Aggiorna anche il connettore sul PC se lo utilizzi.
2. All'avvio il server applica [Schema.sql](../src/MoscoGame.Api/Schema.sql). La migrazione elimina `starter_cards`, la tabella delle vecchie carte fornite con il gioco. Aggiunge i campi per organizzare i mazzi e conteggiare gli utilizzi. La vista `deck_entries` legge gli archivi esistenti. Nessuna copia di carte viene creata al riavvio.
3. In **Regia → Carte e archivi → Panoramica** verifica quantità e stati. Le importazioni precedenti senza nome di mazzo compaiono in **Carte importate**. Le altre raccolte mantengono i dati e le approvazioni nelle rispettive tabelle, con nomi come **Carte preparate**, **Disegni**, **Canzoni** e **Personaggi approvati**.
4. Su una nuova installazione gli archivi sono vuoti. Importa una [carta di prova](../README.md#importare-una-carta) o genera e approva un lotto. In una partita già avviata la carta corrente rimane nel salvataggio. Per i turni successivi controlla la disponibilità nei mazzi scelti. Se il tabellone si blocca per mancanza di carte, aggiungile alla fonte indicata e premi **Riprova**.

Le carte importate per prove ritirate rimangono in PostgreSQL. Il server le esclude dai conteggi, dagli elenchi e dalle nuove estrazioni. Per tornare alla versione precedente con il suo vecchio archivio di sistema usa il backup precedente alla migrazione. Limita l'accesso ai backup che contengono soluzioni, immagini e dati degli organizzatori.

La [pulizia dei contenuti](RESET-CONTENUTI.md) è un’operazione separata e facoltativa. Richiede conferma esplicita e cancella archivi, statistiche e partite di **tutti gli account**, compresi i laboratori. Conserva account, configurazioni e registrazioni dei dispositivi.

### Continuità della coda

La vista `generation_queue` riunisce i lotti di tutti i giochi per organizzatore. Alla prima migrazione i lavori aperti entrano nella stessa coda in ordine di creazione. Le pause manuali restano valide e prosegue un solo lotto per volta. Al riavvio il server ritrova le bozze, le pause e i tentativi programmati (`generation_controls`), i soggetti già usati e quelli di riserva (`editorial_plans`).

Un problema di rete sospende la coda con un primo tentativo dopo un minuto. Per un limite di quota il primo tentativo arriva dopo 15 minuti. L’attesa raddoppia fino a sei ore. Se manca l’accesso, ripristina il collegamento e premi **Riprendi coda**. Un errore circoscritto al lotto può lasciarlo **Parziale** e permette di passare al successivo. Consulta la [guida ai comandi e all’approvazione](../README.md#coda-di-generazione).

### Statistiche delle carte

A turno concluso il server aggiorna `card_statistics` per origine, carta e gioco. Registra utilizzi, esiti finali corretti o errati, salti, scadenze, millisecondi di gioco e indizi mostrati. Conta ogni carta di **Parole vietate** separatamente. Una risposta errata seguita da una riapertura non costituisce un nuovo utilizzo. Annullare la prova sottrae i dati del turno.

Sono escluse simulazioni e carte estranee agli archivi, comprese le generazioni estemporanee. La tabella aggregata non contiene giocatori, stanze o risposte. Il conteggio **Utilizzi** dei mazzi resta distinto. La raccolta dei dati non cambia la difficoltà.

### Aggiornamento del catalogo

Prima di aggiornare concludi le prove in corso e salva un backup di PostgreSQL. Se una partita comprende una prova ritirata ancora da giocare, prosegue in modalità manuale conservando squadre e punti. Se la prova ritirata era in corso, viene chiusa senza assegnare nuovi punti. Le carte storiche restano nel database.

Per il [Morphing](MORPHING.md) verifica la foto nella scheda Personaggi. Il server collega le immagini già approvate quando la corrispondenza è univoca.

## Contratti principali

I POST usano JSON. Per le operazioni web che modificano lo stato inviare `X-Mosco: 1` e il cookie di sessione protetto. L'ESP32 utilizza un token distinto. Le risposte di errore includono `error`.

| Percorso | Operazione |
| --- | --- |
| `POST /api/register`, `POST /api/login` | `name`, `password`. Un nuovo login revoca la sessione precedente dello stesso account |
| `GET /api/me`, `POST /api/logout` | Leggere o revocare la sessione corrente |
| `GET /api/rooms`, `POST /api/rooms` | Elencare le proprie partite o crearne una con `name` |
| `POST /api/enter` | Entrare con `code` durante la formazione delle squadre |
| `GET /api/rooms/{id}` | Vista per il ruolo corrente, azioni consentite, versione e orologi |
| `POST /api/rooms/{id}/performer` | [Telefono della regia in prestito](../README.md#passare-il-telefono-per-una-prova-di-squadra). La scheda che avvia la prova con `performerKey` conserva la chiave in memoria e invia `key` e `window` per ottenere la carta. `hide: true` revoca la chiave |
| `POST /api/rooms/{id}/moves` | Comando con `type`, `revision`, `requestId` univoco e parametri indicati in [Move](../src/MoscoGame.Core/Models.cs) |
| `POST /api/guest` | Codice di una partita in attesa e soprannome. Sessione di 24 ore limitata a quella partita, senza privilegi di regia |
| `GET /api/controllers` | Elenco pulsanti del proprietario, senza credenziali |
| `GET/POST /api/screens`, `POST /api/screens/{id}/{assign,release,revoke}` | Registro TV personale e gestione della partita assegnata |
| `GET /api/chat`, `POST /api/chat/{link,revoke}` | Stato, modello, compatibilità, associazione e revoca del connettore personale |
| `GET /api/chat/settings`, `POST /api/chat/settings` | Preferenze dell’organizzatore. Il campo `instructions` contiene solo le chiavi dei giochi da modificare. Una stringa vuota ripristina le istruzioni iniziali |
| `POST /api/chat/server/link`, `GET /chatgpt-pair.py` | L’organizzatore autenticato richiede un codice monouso e scarica il programma di associazione |
| `POST /api/chat/server/{start,finish}` | Il programma presenta il codice come Bearer, avvia e conclude l’autorizzazione OAuth |
| `POST /api/chat/poll`, `POST /api/chat/result` | Il connettore usa il protocollo 2 e con `poll?editorial=true` dichiara il supporto alla pianificazione. La consegna richiede il riferimento alla richiesta, il modello e la revisione completata |
| `POST /api/tv/pair`, `POST /api/tv/check`, `POST /api/rooms/{id}/pair` | Codice TV temporaneo, verifica con segreto monouso, approvazione da parte del proprietario |
| `POST /api/controllers` e `POST /api/controllers/{id}/revoke` | Registrare una scheda con `name` univoco per organizzatore o invalidarne definitivamente il token. Massimo 32 schede per account |
| `POST /api/rooms/{id}/device` e suffisso `/revoke` | Assegnare o liberare una scheda con `teamId` e `controllerId`. Il percorso precedente con solo `teamId` resta temporaneo per 12 ore |
| `GET /api/device`, `POST /api/device` | Leggere modalità e finestra, inviare pressione autenticata con `window` e `requestId` |
| `GET /api/cards`, `POST /api/cards`, `DELETE /api/cards/{id}` | Archivio personale. I dati della carta già in partita restano nel checkpoint |
| `GET /api/decks`, `GET /api/decks/{game}` | Conteggi per gioco e mazzo, poi elenco delle carte accessibili. Il parametro facoltativo `roomId` sulla panoramica include le risorse della partita del proprietario |
| `POST /api/decks/{game}/{import,export,move}` | Importare carte, esportare la selezione o spostarla in un mazzo. L'importazione usa `deck` e `cards` per un solo gioco |
| `POST /api/prepared/{kind}`, `POST /api/sketches`, `POST /api/people` | Accodare un lotto testuale o musicale (`song`), di disegni o di personaggi con foto. Oltre alle opzioni specifiche, `target` da 1 a 1.000 (predefinito 100), `country` Italia, `difficulty: 0` per il misto e `mix: [40,45,15]` con tre percentuali intere che sommano a 100. Restituisce `id` e `wave` |
| `GET /api/queue` | Stato generale, eventuale `retryAt` e lotti ordinati. `wave` raggruppa i lotti della stessa coda. `ready` diventa vero quando tutti sono `complete`, `partial` o `cancelled` |
| `POST /api/queue/{action}`, `POST /api/queue/{id}/{action}` | `pause`, `resume`, `cancel` per tutta la coda o per un lotto. Per il lotto inviare la `revision` numerica. Sono disponibili anche `duplicate` e, se `editable`, `up`, `down`, `delete`, `edit` con `options` complete |
| `GET/POST /api/queue/ready` | Conteggio e approvazione delle bozze idonee già generate dell’organizzatore, escluse le schede con foto. Filtro facoltativo `kind` per gioco. Inviare in POST `revision` e `through` ottenuti dal GET con lo stesso filtro. Le carte successive restano in bozza. In caso di 409 aggiornare i dati |
| `GET/POST /api/queue/{wave}/review` | Il GET restituisce riepilogo, segnalazioni e quantità approvabili. A coda conclusa inviare la stringa `revision` del riepilogo e `mode` tra `manual`, `automatic`, `selective`. Specificare `batch` per un solo lotto. Con errore 409 rileggere il riepilogo prima di confermare |
| `POST /api/generate` | Anteprima testuale per `game`, `profile` e `provider=chatgpt`. Permette l’anteprima di Parole vietate, che in partita usa solo carte già pronte |
| `GET/POST /api/rooms/{id}/guidance` | Consultare o modificare le indicazioni per le prossime generazioni AI del tabellone. Accesso riservato al proprietario |
| `/hub` | SignalR. Dopo `Watch(id)`, il messaggio `Changed(revision)` invita a richiedere la vista aggiornata |

Nei comandi `start` e `board` la mappa `sources` specifica una fonte per gioco. Per esempio, `{"quiz":{"mode":"ai","topic":"Geografia","instructions":"Domande sui fiumi"},"words":{"mode":"deck","decks":["Natura"]}}`. Un elenco `decks` vuoto comprende tutti i mazzi disponibili della fonte. Per la musica servono il telecomando Echo del proprietario, la TV e il consenso. Per la difficoltà, il profilo generale usa 0 per Tutte. La singola prova usa 0 per ereditare il profilo e -1 per Tutte. I livelli specifici vanno da 1 a 3. I campi di guida valgono solo per la partita in questione.

I comandi `start` e `board` con musica richiedono `playerId`, `echoSong: true`, `musicConsent: true` e la fonte AI o `songArchive: true`. In simulazione serve anche `labMusicConsent: true`. Solo il proprietario può avviare l’audio reale.

Con un codice 409 ricaricare la stanza. Ritentare una richiesta di esito incerto con lo stesso identificativo e non eseguire automaticamente nella finestra successiva una pressione rimasta in sospeso. I comandi di gioco vengono serializzati per stanza con un blocco di riga PostgreSQL. Stato, registro dei punti e ricevuta sono persistiti prima della notifica. Il browser rilegge periodicamente la vista anche in caso di mancata notifica.

## Continuità del servizio

Ogni istanza assume un blocco esclusivo PostgreSQL. Il prototipo ammette un processo attivo per database con molte stanze, con un limite iniziale di 20 partite aperte per proprietario tramite `MaxActiveRoomsPerOwner`. Le simulazioni hanno un limite separato di due stanze aperte per proprietario tramite `MaxActiveLabsPerOwner`. Le stanze sospese occupano un posto nella rispettiva categoria. Una sospensione esplicita conserva lo stato. Alla ripartenza una prova rimasta in corso passa in fermo tecnico, usando l'ultima conferma di attività o l'ultima modifica persistita. L'intervallo nominale di aggiornamento è 250 ms e non costituisce una garanzia sull'errore del timer. La regia può riprendere dal punto salvato. Una gara di prenotazione segue l'ordine osservato dal server, non l'istante fisico esatto di pressione.

Le scelte modificabili per la prova sono durata, tempo di risposta, numero di giri iniziali, passaggi, esecutore, salto della finestra, carta e matrice di visibilità. In modalità manuale la regia sceglie il gioco a ogni turno. Sul tabellone un errore di generazione o una risorsa indisponibile lasciano invariati prova, squadra e ordine dei turni. Le votazioni non hanno una scadenza automatica. Se una squadra si disconnette, ricollegare il giocatore o trasferire la funzione ufficiale a un altro componente. Una penalità di pausa respinta rimane nel registro anche se viene annullata la prova.

## Certificati, proxy e limiti

Per TV ed ESP32 scegliere un certificato pubblico con catena riconosciuta sia dal sistema Android/Fire OS sia dal bundle ESP-IDF. In LAN privata si può incorporare una CA dedicata nelle build [TV](../tv/README.md) e [firmware](../firmware/README.md). Il certificato del profilo localhost è riservato al computer di prova. Il [rinnovo locale](../README.md) mantiene le password e richiede di ricreare il servizio game per rimontare il PFX.

Senza `MOSCO_KNOWN_PROXIES` l'app usa l'indirizzo della connessione. Per un proxy amministrato impostare il suo IP esatto, ad esempio `MOSCO_KNOWN_PROXIES=10.10.0.5`. Per più ingressi alternativi usare IP separati da virgole. Il proxy deve sovrascrivere `X-Forwarded-For` con l'indirizzo del client e, nel profilo HTTP interno, impostare `X-Forwarded-Proto` a `https` esclusivamente per richieste provenienti dall'ingresso TLS. Viene considerato solo l'ultimo salto. Evitare configurazioni globali che abilitino l'inoltro da qualunque mittente. Limitare l'accesso diretto a Kestrel.

I limiti per minuto hanno due livelli. Login, registrazione e avvio dell'abbinamento TV condividono 60 richieste per IP. Gli ospiti hanno un limite di 120 ingressi per IP. Gli ingressi con account consentono 180 per IP e 60 per sessione, la generazione diretta 120 e 12. Il traffico ordinario consente 24.000 per IP e 6.000 per sessione verificata. I pulsanti hanno 36.000 per IP e 7.200 per credenziale verificata. La regia mostra solo i propri dispositivi e l'ultimo stato noto. Il polling ESP32 predefinito è ogni 500 ms. Un pulsante offline resta assegnato finché la regia lo scollega o termina la partita.

## Continuità e conservazione

Il server ritenta una volta dopo 150 ms un errore temporaneo del clock se la stessa sessione PostgreSQL è ancora aperta. Se perde il blocco esclusivo o fallisce il nuovo tentativo, il processo si arresta. Al riavvio controllare in regia le prove in fermo tecnico e riprenderle singolarmente.

La manutenzione ogni sei ore elimina lo storico di generazione oltre 90 giorni UTC e i comandi delle sole partite concluse da oltre 30 giorni. I punteggi restano nello stato della partita. Le partite restano archiviate per impostazione predefinita. Impostando `MOSCO_FINISHED_DAYS` a un numero positivo di giorni, fino a 36500, vengono eliminate definitivamente le partite concluse più vecchie della soglia con partecipazioni, abbinamenti e comandi collegati. Prima di attivare la cancellazione verificare un ripristino da backup. Il valore 0 la disabilita. Le partite sospese, gli account, le carte salvate e le registrazioni dei pulsanti restano disponibili. La regia consente al proprietario di eliminare definitivamente una partita in attesa, sospesa, a fine prova o conclusa. L'API verifica l'identità del proprietario, la revisione e lo stop confermato dell'eventuale lettore musicale. I punteggi, le partecipazioni, le sessioni ospiti, i comandi e i ritratti con ambito stanza vengono cancellati; TV, ESP32, lettori e risorse personali registrati restano disponibili senza assegnazione. Le partite degli altri non possono essere cancellate. La pulizia automatica non elimina partite con un lettore audio ancora riservato.

In Regia → Account e dati personali è disponibile l'eliminazione irreversibile del proprio account con verifica della password. Prima occorre eliminare le partite possedute, chiedere agli altri proprietari di eliminare le partite a cui si è partecipato (i nomi compaiono anche nello stato storico), e revocare ChatGPT ed Echo. Revocare anche presso OpenAI/Amazon e rimuovere i profili dei connettori esterni; non è promessa una revoca remota automatica. La cancellazione rimuove account, sessioni, carte, risorse, ritratti, profili personali MoscoGame, lotti e indizi. Backup, filesystem dei servizi esterni e copie di contenuti già utilizzati in altre stanze richiedono la politica amministrativa dell'installazione.

Le route di amministrazione hanno limiti IP e sessione separati da polling e gioco. I limiti dei dispositivi sono distinti; il tetto per IP resta necessario prima dell'autenticazione. I proxy devono inoltrare solo gli indirizzi verificati.
