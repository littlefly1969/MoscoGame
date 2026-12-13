# Portare MoscoGame su una rete di prova

## Istanza privata

Il profilo Compose è destinato a un computer di prova. Il contenitore del gioco esegue Kestrel con un utente senza privilegi. PostgreSQL ascolta sul loopback condiviso fra i due contenitori. L'account applicativo può creare le tabelle nel database dedicato e non ha privilegi di superutente. Il comando iniziale genera password distinte. La creazione del ruolo avviene solo su un volume nuovo. Lo schema iniziale è in [Schema.sql](../src/MoscoGame.Api/Schema.sql).

Per una LAN o un host cloud controllato, usare un nome DNS raggiungibile dai dispositivi e un certificato per quel nome. Nel file locale `.env` impostare `GAME_HOST` al nome senza protocollo o porta, `BIND_ADDRESS` all'indirizzo dell'interfaccia privata e `PFX_PASSWORD` alla password effettiva del PFX. Montare il proprio PFX in `certs/game.pfx`. Aprire il servizio soltanto ai dispositivi del gruppo. Collegare la regia con lo stesso indirizzo usato dagli altri dispositivi, ad esempio `https://gioco.example.org:8443`. Verificare anche la connessione WSS a `/hub`. Il codice TV è distinto dall'invito dei giocatori.

Per un'installazione gestita si può usare direttamente l'immagine del [Dockerfile](../Dockerfile). Configurare il certificato Kestrel, `AllowedHosts` e `ConnectionStrings__Postgres` con i segreti della piattaforma. Se il database è remoto, impostare `SSL Mode=VerifyFull` nella stringa di connessione e distribuire la CA appropriata. Il server rifiuta HTTP in chiaro e verifica l'origine. Un proxy davanti all'applicazione deve preservare host e origine e mantenere TLS verso Kestrel. Verificare HSTS sul dominio finale.

La registrazione è aperta a chi raggiunge l'istanza. Prima dell'uso su Internet limitare l'accesso, definire il recupero degli account e la MFA per i gestori, centralizzare segreti, log e allarmi, predisporre backup cifrati con prova di ripristino, verificare gli aggiornamenti dello schema e collaudare la politica di conservazione dei dati. Non pubblicare file di configurazione, profili OAuth, dump, token o registri di collaudo.

## Configurazione AI

La CLI personale è descritta nella [guida Plus](../tools/plus/README.md). Il suo file di uscita è una singola carta. Per l'alternativa API, il gestore configura sul server un provider che accetti richieste Chat Completions. Il sito non raccoglie password o token OpenAI dai giocatori.

| Variabile | Valore e uso |
| --- | --- |
| `MOSCO_AI_ENABLED` | `false` di default. Impostare `true` solo per autorizzare l'uso del provider scelto |
| `MOSCO_AI_ALLOWED_IDS` | ID degli account MoscoGame autorizzati, separati da virgola. Il campo `id` di `/api/me` identifica l'account connesso |
| `MOSCO_AI_ENDPOINT` | URL HTTPS completo del provider, generalmente con suffisso `/v1/chat/completions`, senza parametri o credenziali |
| `MOSCO_AI_MODEL` | Identificatore di un modello abilitato sul provider |
| `MOSCO_AI_API_KEY` | Credenziale del gestore, se richiesta dal provider |
| `MOSCO_AI_DAILY_REQUESTS` | Budget giornaliero condiviso, predefinito 40. Ogni anteprima o generazione riserva due richieste in anticipo, anche in caso di errore |

Il modello genera una carta italiana, il programma verifica struttura, lunghezze e coerenza, poi effettua una valutazione separata con il modello configurato. Questa valutazione può ancora sbagliare. Usare l'approvazione umana per i mazzi destinati ad altre persone. Non immettere segreti o dati personali nei temi. Impostare anche un limite di spesa nel servizio esterno. Il conteggio delle richieste non garantisce un costo massimo in euro. La tabella `generation_usage` conserva utente, giorno, tipo di prova, stato della prenotazione e token se disponibili. Una generazione interrotta può rimanere prenotata.

Per il morphing preparare da 4 a 12 immagini PNG in ordine, al massimo 48 KiB per fotogramma e 1 MiB per carta JSON. Impostare `game` a `morph`, `answer` alla soluzione e `frames` a un elenco di URI `data:image/png;base64,...`. Usare soltanto materiali autorizzati. Nella vista dei partecipanti compare solo il fotogramma consentito in quel momento. Il proprietario dell'archivio può sempre rivedere le proprie carte e conoscerne la soluzione. Per una gara fra squadre, affidare l'archivio a una regia esterna.

## Contratti principali

I POST usano JSON. Per le operazioni web che modificano lo stato inviare `X-Mosco: 1` e il cookie di sessione protetto. L'ESP32 utilizza un token distinto. Le risposte di errore includono `error`.

| Percorso | Operazione |
| --- | --- |
| `POST /api/register`, `POST /api/login` | `name`, `password`. Un nuovo login revoca la sessione precedente dello stesso account |
| `GET /api/me`, `POST /api/logout` | Leggere o revocare la sessione corrente |
| `GET /api/rooms`, `POST /api/rooms` | Elencare le proprie partite o crearne una con `name` |
| `POST /api/enter` | Entrare con `code` durante la formazione delle squadre |
| `GET /api/rooms/{id}` | Vista per il ruolo corrente, azioni consentite, versione e orologi |
| `POST /api/rooms/{id}/moves` | Comando con `type`, `revision`, `requestId` univoco e parametri indicati in [Move](../src/MoscoGame.Core/Models.cs) |
| `POST /api/tv/pair`, `POST /api/tv/check`, `POST /api/rooms/{id}/pair` | Codice TV temporaneo, verifica con segreto monouso, approvazione da parte del proprietario |
| `POST /api/rooms/{id}/device` e suffisso `/revoke` | Associare o revocare il pulsante di `teamId` |
| `GET /api/device`, `POST /api/device` | Leggere modalità e finestra, inviare pressione autenticata con `window` e `requestId` |
| `GET /api/cards`, `POST /api/cards`, `DELETE /api/cards/{id}` | Archivio personale. I dati della carta già in partita restano nel checkpoint |
| `POST /api/generate` | Anteprima per `game`, `topic` e `difficulty` da 1 a 3. Per la generazione diretta inviare `generate: true` nel comando `start` |
| `/hub` | SignalR. Dopo `Watch(id)`, il messaggio `Changed(revision)` invita a richiedere la vista aggiornata |

Con un codice 409 ricaricare la stanza. Ritentare una richiesta di esito incerto con lo stesso identificativo e non eseguire automaticamente nella finestra successiva una pressione rimasta in sospeso. I comandi di gioco vengono serializzati per stanza con un blocco di riga PostgreSQL. Stato, registro dei punti e ricevuta sono persistiti prima della notifica. Il browser rilegge periodicamente la vista anche in caso di mancata notifica.

## Continuità del servizio

Ogni istanza assume un blocco esclusivo PostgreSQL. Il prototipo ammette un processo attivo per database con molte stanze, con un limite iniziale di 20 partite aperte per proprietario tramite `MaxActiveRoomsPerOwner`. Una sospensione esplicita conserva lo stato. Alla ripartenza una prova rimasta in corso passa in fermo tecnico, usando l'ultima conferma di attività o l'ultima modifica persistita. L'intervallo nominale di aggiornamento è 250 ms e non costituisce una garanzia sull'errore del timer. La regia può riprendere dal punto salvato. Una gara di prenotazione segue l'ordine osservato dal server, non l'istante fisico esatto di pressione.

Le scelte modificabili per la prova sono durata, tempo di risposta, numero di giri iniziali, passaggi, esecutore, salto della finestra, carta e matrice di visibilità. La regia sceglie il modulo a ogni turno. Le votazioni non hanno una scadenza automatica. Se una squadra si disconnette, ricollegare il giocatore o trasferire la funzione ufficiale a un altro componente. Una penalità di pausa respinta rimane nel registro anche se viene annullata la prova.
