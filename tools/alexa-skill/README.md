# MoscoGame · Risposte con Alexa in italiano

Usa il tuo Echo in modalità **Development**. Ogni volta che compare **Soluzione**, la squadra può scrivere oppure dettare. Il testo si può correggere e l'unico invio valido resta **Conferma risposta**. Il timer continua. Avvisa i partecipanti che la voce passa ad Amazon e che le altre squadre possono sentire ciò che si dice nella stanza.

## 1. Crea la Skill

1. Apri la [Alexa Developer Console](https://developer.amazon.com/alexa/console/ask) con l'account Amazon associato all'Echo. Se è il primo accesso, completa la registrazione sviluppatore. Imposta anche l'Echo su italiano.
2. Scegli **Create Skill**. Inserisci **MoscoGame** e seleziona **Italian (IT)** come lingua primaria.
3. Come tipo di esperienza scegli **Games & Trivia** se disponibile, con modello **Custom**. Per l'hosting scegli **Provision your own backend resources**. Il servizio HTTPS è integrato in MoscoGame.
4. Scegli **Start from Scratch** e completa la creazione. Copia lo **Skill ID** dalla pagina **Endpoint** o dalla lista delle Skill. Deve iniziare con `amzn1.ask.skill.`. Non servono Client Secret, cookie, credenziali AWS o accesso alle registrazioni vocali.
5. In **Build → Interaction Model → JSON Editor** seleziona la lingua italiana. Apri [it-IT.json](it-IT.json), premi **Raw**, copia l'intero JSON e sostituisci il contenuto dell'editor della nuova Skill. Premi **Save Model** e **Build Model**. Attendi la conferma di compilazione.
6. Verifica che il nome di invocazione sia **mosco gioco**, due parole. È la frase che il connettore .NET usa. Lascia disattivati Account Linking e acquisti.
7. In **Build → Endpoint** scegli **HTTPS** e imposta **Default Region** su `https://moscogame.littlefly.it/api/alexa/skill`. Se il tuo dominio pubblico è diverso, sostituisci soltanto il dominio. Per un certificato pubblico emesso per questo host scegli **My development endpoint has a certificate from a trusted certificate authority**. Se il certificato è wildcard, scegli l'opzione wildcard. Salva con **Save Endpoints**.
8. In **Test** imposta **Skill testing is enabled in → Development**. Lascia la Skill in sviluppo. Per questa prova non servono distribuzione, beta o invio in certificazione.

## 2. Attiva il server 180

Aggiorna il server e il connettore .NET alla stessa versione contenente questa modifica. Il server accetta una sola Skill configurata. Senza ID la funzione resta disattivata. Il connettore personale mantiene il suo profilo esistente. Quando il rilascio aggiorna i connettori già attivi, non occorre ripetere l'accesso ad Amazon. Per una prima installazione segui la [guida al connettore nativo](../alexa-dotnet/README.md).

Esegui a partita ferma nella directory di installazione, quella che contiene `deploy/.env`. Incolla lo Skill ID quando richiesto. Il blocco controlla il rilascio e conserva gli altri parametri.

```bash
(
  set -euo pipefail
  cd deploy
  grep -q 'MOSCO_ALEXA_SKILL_ID:' compose.yaml || { echo "Aggiorna prima MoscoGame"; exit 1; }
  read -r -p "Skill ID Amazon > " skill
  [[ "$skill" =~ ^amzn1\.ask\.skill\.[a-zA-Z0-9-]{1,128}$ ]] || { echo "Skill ID non valido"; exit 1; }
  umask 077
  tmp=$(mktemp .env.XXXXXX)
  trap 'rm -f "$tmp"' EXIT
  awk '!/^MOSCO_ALEXA_SKILL_ID=/' .env > "$tmp"
  printf 'MOSCO_ALEXA_SKILL_ID=%s\n' "$skill" >> "$tmp"
  if (( EUID == 0 )); then chown --reference=.env "$tmp"; fi
  docker compose --env-file "$tmp" config --quiet
  mv -f "$tmp" .env
  docker compose up -d --no-deps --no-build --pull never game
)
```

Per impostare la variabile a mano, modifica la sola riga `MOSCO_ALEXA_SKILL_ID=amzn1.ask.skill.…` in `deploy/.env` e ricrea il servizio `game` da `deploy`. Per disattivare la voce, rimuovi quella riga e ricrea il servizio. Il controllo musicale resta indipendente.

Il proxy deve consentire ad Amazon di inviare POST JSON sul percorso esatto `/api/alexa/skill` in HTTPS sulla porta 443. Il corpo originale e le intestazioni `SignatureCertChainUrl` e `Signature-256` devono arrivare integri. Se la regia è riservata alla LAN, limita l'eventuale eccezione pubblica a questo solo percorso. Mantieni i controlli del proxy su tutte le altre pagine. Il server deve avere l'orologio sincronizzato e poter leggere la catena dei certificati da `https://s3.amazonaws.com/echo.api/`.

Prova dal terminale prima dell'abbinamento.

```bash
curl -sS -o /dev/null -w 'HTTP %{http_code}\n' \
  -H 'Content-Type: application/json' -d '{}' \
  https://moscogame.littlefly.it/api/alexa/skill
```

Con la Skill configurata la richiesta senza firma deve ricevere **400**. Un **404** può indicare che manca lo Skill ID o il percorso. Un **403** può segnalare un blocco del proxy o un server vecchio. Questo controllo non prova che l'Echo sia raggiungibile.

## 3. Abbina il tuo Echo

1. In **Regia → Le mie risorse → Telecomando Echo** scegli un Echo singolo, online, già collegato tramite .NET. Premi **Aggiorna Echo**. I gruppi e il vecchio connettore Node non supportano l'avvio vocale.
2. Apri **Risposte con Alexa**. Sullo stesso apparecchio pronuncia **Alexa, apri mosco gioco**. Al primo avvio Alexa legge due volte un codice di otto cifre. Usa l'Echo fisico perché il simulatore della console ha un'identità diversa.
3. Inserisci il codice nella regia entro due minuti, compresi eventuali zeri iniziali. Premi **Collega voce**. Per ottenere un nuovo codice, riapri la Skill sull'Echo ancora da abbinare.
4. In **Partita assegnata** seleziona la stanza. Preferisci un solo Echo vocale per partita. Fra più Echo abbinati la precedenza va al lettore della prova musicale, poi al primo per nome.
5. Se cambi dispositivo o profilo, usa **Scollega voce** e ripeti l'abbinamento sulla nuova uscita. La revoca del telecomando elimina anche l'abbinamento.

## 4. Prova insieme a due squadre

1. Crea una partita normale con due squadre. Per la prima prova scegli **Domande**, una carta con risposta breve e 30 secondi di risposta. La simulazione di laboratorio esclude i comandi Echo.
2. Prenotati. Sul telefono autorizzato scegli **Rispondi con Alexa**. L'avvio remoto usa il protocollo sperimentale del connettore. Se non senti la domanda, dopo aver premuto il pulsante di' **Alexa, apri mosco gioco** sul dispositivo abbinato.
3. Quando Alexa dice **Dimmi la risposta**, rispondi per esempio **Roma**. Se serve, prova **Rispondo Roma**. Controlla **Soluzione**, correggi il testo e premi **Conferma risposta** prima dello scadere. Una bozza da sola non assegna punti.
4. Prova a scrivere durante la dettatura. La scrittura annulla l'attesa sul telefono. Se avevi già scritto qualcosa, puoi scegliere se sostituirlo con la dettatura. Per interrompere anche l'ascolto sull'Echo, di' **Alexa, annulla**.
5. Verifica che l'altra squadra e la TV non ricevano la bozza. In modalità **Solo regia** può dettare chi inserisce la risposta per la squadra autorizzata.
6. Prova poi **Indovina la canzone**. Dopo la pausa confermata, controlla avvio, risposta errata e ripresa del brano. Su alcuni Echo l'apertura di una Skill può alterare la sessione musicale. Se accade, usa il testo durante la prova musicale. Le verifiche di titolo, artista, posizione e stato restano attive.

Il pulsante serve per le prove con un campo di soluzione individuale. Le sequenze simultanee di **Metti in ordine**, i pulsanti di esito di **Disegno** e **Parole vietate** mantengono le rispettive regole. In **Scova la parola** verifica personalmente accenti e punteggiatura.

## Protezioni e limiti

Il servizio verifica firma SHA-256, URL e catena dei certificati, nome SAN, orario entro 150 secondi, ID della Skill, lingua italiana e duplicati. L'abbinamento conserva due impronte sul telecomando. Una identifica la combinazione tra Skill, utente Alexa e dispositivo, l'altra l'uscita del connettore. Il server riceve il valore interpretato da Amazon tramite `AMAZON.SearchQuery`. Non riceve l'audio. La bozza viene conservata in memoria fino al primo ritiro, all'annullamento o alla scadenza, al massimo 25 secondi con pulizia periodica. Le risposte confermate seguono le normali regole del gioco. Il timer non viene prolungato e la scadenza della prova conserva i suoi effetti.

Riferimenti Amazon per [test su un Echo](https://developer.amazon.com/en-US/docs/alexa/test/test-your-skill-overview.html), [endpoint HTTPS](https://developer.amazon.com/en-US/docs/alexa/custom-skills/host-a-custom-skill-as-a-web-service.html), [dialogo](https://developer.amazon.com/en-US/docs/alexa/custom-skills/dialog-interface-reference.html) e [tipi di slot](https://developer.amazon.com/en-US/docs/alexa/custom-skills/slot-type-reference.html).
