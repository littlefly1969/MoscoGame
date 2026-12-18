# Verifica silenziosa dei brani

Il controllo preventivo è facoltativo. Puoi approvare un lotto e usarlo con Echo anche senza questa configurazione. La ricerca automatica è **disattivata per impostazione predefinita**. Le [API Amazon Music](https://developer.amazon.com/docs/music/API_web_overview_v2.html) sono in beta chiusa. I [requisiti del programma](https://developer.amazon.com/docs/music/requ_AM-Program-Requirements.html) richiedono l’approvazione del prodotto e al punto 2.7 escludono l’uso di contenuti Amazon Music nei giochi, inclusi i quiz. Attiva questa funzione solo se Amazon ha autorizzato esplicitamente questo uso e il territorio italiano. Il login Alexa e l’abbonamento musicale da soli non lo consentono.

## Configurazione

Solo il servizio `game` riceve queste variabili. Usa un gestore di segreti o il file privato `deploy/.env` sul server (`.env` per Compose locale). Limita l’accesso al file e a Docker. Evita di condividere l’output di `docker compose config` o `docker inspect`, che può contenere credenziali.

| Variabile | Valore |
|---|---|
| `MOSCO_AMAZON_MUSIC_AUTHORIZED` | `true` solo dopo l’autorizzazione specifica di Amazon |
| `MOSCO_AMAZON_MUSIC_DEVICE_ID` | Identificativo stabile e univoco dell’installazione, ad esempio un UUID |
| `MOSCO_AMAZON_MUSIC_TOKEN_FILE` | Percorso nel container, ad esempio `/run/mosco-amazon/token`. Il servizio rilegge il file a ogni verifica. |
| `MOSCO_AMAZON_MUSIC_TOKEN` | Token statico di accesso Login with Amazon. Viene utilizzato soltanto quando il percorso del file è vuoto. |

Il [token LWA](https://developer.amazon.com/docs/music/API_web_LWA.html) scade normalmente dopo un’ora. Il rinnovo è esterno a MoscoGame. Per la rotazione senza riavvio, configura una sola volta la variabile del percorso e lascia vuota quella del token statico. Applica la configurazione quando non ci sono partite in corso. Non inserire password, cookie Alexa o token di rinnovo in questi campi.

Compose monta in sola lettura la directory dedicata `deploy/amazon-token/` (in locale `amazon-token/`) in `/run/mosco-amazon/`. Il gestore esterno scrive nella stessa directory un file temporaneo con il solo token di accesso, ambito `music::catalog`, senza prefisso `Bearer`. Limita i permessi al gestore e all’utente di `game` e sostituisci `token` con una rinomina atomica. Il controllo successivo legge subito il nuovo token. Se il file configurato manca, è illeggibile o contiene caratteri non validi, la ricerca resta indisponibile. Le partite e le approvazioni restano operative.

## Cosa viene verificato

Ogni verifica invia titolo e artista a [Search tracks V2](https://developer.amazon.com/docs/music/API_web_search_v2.html) per il mercato italiano. Esamina i primi 20 risultati, con un limite di sei secondi. Il controllo non avvia audio, non interroga il lettore e non modifica il volume.

- `manual` indica una conferma personale di titolo e artista.
- `matched` indica che titolo e artisti coincidono, ignorando maiuscole e punteggiatura. Accenti, collaborazioni e diciture come “Live” o “Remix” restano significativi.
- `mismatch` indica che i risultati esaminati non contengono una corrispondenza esatta.
- `missing` indica una ricerca senza risultati.
- `unavailable` indica che la verifica non è riuscita, anche per configurazione assente o token scaduto.

La corrispondenza nel catalogo non garantisce che l’Echo riproduca quella versione o che l’account possa ascoltarla.

Per eseguire il test locale con risposte simulate, senza credenziali e senza rete, usa `dotnet run --project tests/MoscoGame.Amazon.Tests -c Release` dalla radice del repository con .NET 10 installato.
