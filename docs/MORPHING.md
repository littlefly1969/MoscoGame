# Morphing e regole delle prove pubbliche

## Prima prova con due immagini

1. Apri **Regia → Le mie risorse → Archivio volti e maschere**. Per materiale riservato a una partita apri **Dispositivi e regole** dalla partita.
2. Seleziona un’immagine di partenza e imposta **Maschera di partenza**. Centra il volto con lo zoom e il trascinamento. Posiziona i cinque punti su occhi, naso, centro della bocca e mento. Gli occhi sono ordinati come appaiono sullo schermo. Controlla il ritaglio, conferma i diritti e salva.
3. Ripeti per almeno un **Volto da indovinare**. Inserisci il nome, le risposte alternative e la difficoltà del personaggio. Volti frontali di dimensioni simili danno i risultati migliori. Una maschera può essere riutilizzata per più prove.
4. In regia manuale scegli **Morphing → Fonte della prova → Volti**, quindi maschera, ambito e categoria. Con **Fai scegliere il volto a ChatGPT** autorizzi l’invio dei nomi e delle informazioni descrittive dei candidati. Per una prova interamente locale lascia la casella disattivata.
5. Con 30 fotogrammi e 10 secondi finali la prova dispone di 40 secondi di gioco effettivo. Il server prepara e registra la sequenza completa prima di avviare il timer. Il fotogramma iniziale occupa il primo secondo e il trentesimo mostra il risultato. Il volto rimane fermo per gli ulteriori 10 secondi.

## Scelta nel tabellone automatico

Attiva **Morphing** e controlla **Fonte del Morphing**. Con **Volti e maschera dell’archivio** il filtro iniziale è **Solo i miei volti**, inclusi quelli preparati per la stanza. Le schede approvate entrano nel sorteggio se il ritratto è attivo. Scegli la maschera e, se serve, restringi la categoria. Con **Le mie sequenze PNG importate** si usano invece le sequenze del catalogo personale, in ordine casuale.

Il server conta i soggetti diversi richiesti dal calendario e avvisa se mancano carte. Prima del via prepara la sequenza successiva e al momento di mostrarla ricontrolla che il materiale sia ancora disponibile. Il tabellone esclude le illustrazioni di esempio, la generazione AI e le carte di riserva per questa prova anche se attive per gli altri giochi.

Ogni telefono ufficiale preme **Sono pronto** prima del conto alla rovescia. TV e telefoni mostrano lo stesso fotogramma. Tra i telefoni può prenotarsi solo quello ufficiale di una squadra ammessa. Il telefono vincitore scrive la risposta. Il sistema la confronta con il nome e le varianti e mostra l’esito del confronto. Le squadre confermano il risultato con la procedura delle prove pubbliche.

## Preparare un lotto di personaggi

1. Apri **Regia → Le mie risorse → ChatGPT personale** e controlla che il collegamento sia online. Il profilo sul server continua a lavorare con il browser e il PC spenti. Se usi il connettore locale, aggiornalo e tienilo acceso.
2. In **Gestione personaggi** indica il numero di approvazioni desiderate (da 1 a 200, predefinito 100). Scegli archivio personale o, per i gestori abilitati, globale. Puoi scegliere un modello fra quelli del collegamento sul server. Il connettore locale usa il proprio modello.
3. Imposta pubblico, difficoltà del volto da 1 a 5 o mista, categoria, epoca, nazionalità e richieste libere. Puoi modificare anche le istruzioni di base. **Prepara il lotto** avvia il lavoro. Per una prima verifica usa un lotto da due carte.
4. Scegli una proposta dal menu. Esamina le foto, visita la fonte e verifica identità, autore e licenza. Il punteggio stima la qualità per il ritaglio. Puoi richiedere altre foto o caricarne una. Correggi i punti, prova la trasformazione con una tua maschera o con l’esempio e verifica biografia, risposte e indizi. Il mento è stimato. Il riconoscimento automatico della persona non viene eseguito.
5. **Salva dati in bozza** mantiene le correzioni testuali. Se cambi nome riparte la ricerca. Salva prima di rimandare una proposta o cambiare scheda. Foto locali e ritocchi al ritaglio vengono inviati solo per l’anteprima e l’approvazione. La conferma dei diritti si applica al singolo ritratto. **Approva e continua** o Ctrl/⌘ + Invio pubblica la carta in una transazione. **Rimanda** sposta la proposta in fondo e **Scarta e sostituisci** ne richiede una nuova. L’obiettivo conta solo le approvazioni.
6. In **Schede approvate** puoi rivedere e correggere descrizione e indizi. Il nome identifica il gruppo di fotografie. Aggiungi eventuali altre foto dall’archivio con quel nome e quella visibilità. Il Morphing estrae una fotografia per nome. I cinque indizi, dal più difficile al più facile, restano riservati al futuro gioco degli indizi. Non vengono distribuiti ai giocatori.

L’anteprima del lotto usa 10 fotogrammi, uno al secondo. Rimane sul volto finale finché non scegli **Rivedi anteprima**. La maschera scelta resta preferita nella pagina corrente se ancora attiva e accessibile. All’apertura viene preferita una maschera personale. Senza maschere disponibili puoi usare l’esempio solo per l’anteprima. In partita scegli sempre una maschera dell’archivio.

### Come funziona la coda

PostgreSQL conserva un lotto attivo per organizzatore, le proposte, le alternative e lo stato di revisione. Puoi sospendere e riprendere il lavoro. La sospensione non interrompe una chiamata esterna già partita. Dopo il riavvio il server riprende dalla prima operazione non salvata, che può comportare una nuova chiamata. Annullando elimini solo le schede in sospeso e scartate. Le approvazioni restano valide.

Il piano ChatGPT personale produce e rivede fino a quattro schede per volta con due chiamate distinte. Riceve i criteri e fino a 200 nomi recenti dello stesso organizzatore da escludere. Non riceve foto o credenziali del gioco. Il server confronta i nomi normalizzati con l’archivio e le proposte del lotto. Pseudonimi e omonimie richiedono un controllo umano. Dopo tre gruppi di soli doppioni o un errore del connettore il lotto si sospende. Riprendi dopo avere verificato il piano. I criteri restano fissi per il lotto.

### Ricerca delle foto per lotto

**Usa anche fonti alternative** parte sempre deselezionata. La scelta vale soltanto per il lotto in corso, anche dopo una pausa, un riavvio o una nuova ricerca sulla stessa scheda. Se lasci la casella vuota il server non interroga direttamente Wikipedia o Wikimedia Commons, nemmeno se Google non restituisce risultati. La selezione delle foto di Zoom rimane indipendente.

Il browser del servizio `faces` può interrogare Google Immagini senza sessione personale. [Google richiede un’autorizzazione esplicita per l’accesso automatizzato alla ricerca](https://developers.google.com/search/docs/essentials/spam-policies?hl=it#machine-generated-traffic). Solo per un’installazione autorizzata imposta `MOSCO_GOOGLE_IMAGES_AUTHORIZED=true` in `deploy/.env` (in locale `.env`) e riapplica la configurazione Compose. Il valore predefinito è `false`. Se entrambe le ricerche sono disattivate, il lotto prepara le schede e attende il caricamento manuale dei ritratti. In caso di CAPTCHA o richiesta di consenso il servizio sospende le ricerche automatiche su Google per 30 minuti. Non effettua accessi con account personali.

Se compare un CAPTCHA, il proprietario del lotto in pausa può premere **Apri verifica Google** entro cinque minuti. La regia mostra la pagina del browser del server e inoltra solo i tocchi e lo scorrimento. Completa tu la verifica, senza inserire credenziali o dati personali. Se Google torna ai risultati della stessa ricerca, la sospensione viene revocata. Premi **Riprova le foto mancanti e riprendi**. Le schede restano salvate e i volti richiedono comunque l’approvazione individuale.

**Chiudi verifica** termina la sessione. Se Google non offre una verifica utilizzabile, se è richiesta una scelta sulla privacy o se la sessione è scaduta, puoi recuperare le schede con le fonti alternative o attendere la fine della sospensione. Un aggiornamento del server non conserva la pagina di verifica. Per un lotto già in pausa prima dell’aggiornamento riprova le foto mancanti per avviare una nuova ricerca.

Il servizio cerca il nome con «ritratto primo piano», esamina fino a 50 anteprime per pagina in ordine di comparsa e propone le prime cinque idonee. Usa le anteprime disponibili nella pagina o servite da Google e non scarica immagini dai siti degli editori. Risoluzione, grafica della pagina e accessibilità della ricerca possono limitare le proposte. Il filtro considera numero di volti, dimensione, posizione di occhi e bocca, inclinazione, luminosità, nitidezza e somiglianza tra ritagli. La qualità visiva non conferma l’identità. Le foto di Google non hanno una licenza assegnata automaticamente. Verifica fonte, diritti e soggetto prima di approvare ogni singolo volto. La pubblicazione globale richiede anche il campo licenza.

Il lotto si ferma dopo tre ricerche consecutive senza foto e subito se Google blocca l’accesso e le altre fonti sono spente. Il messaggio distingue anteprime assenti, problemi di lettura, fonti non riconosciute e foto scartate dai filtri. In pausa, **Riprova le foto mancanti e riprendi** rimette in coda le schede senza proposte partendo dalla prima pagina. Conserva schede, altre foto e approvazioni. Puoi cambiare le fonti alternative per il resto di questo lotto con la casella sopra il pulsante. **Riprendi** da solo continua la coda esistente.

Con la casella attiva, se servono altri ritratti il servizio consulta Wikipedia in italiano e inglese e Wikimedia Commons. Per queste fonti verifica i metadati di licenza e conserva i crediti. **Cerca altre foto** prova la pagina successiva. **Riprova dalla prima pagina** ricomincia la ricerca. Se non trova ritratti adatti conserva le precedenti proposte per lo stesso nome. Cambiare nome azzera le foto proposte.

Aggiorna insieme i servizi `game` e `faces`. L’immagine Docker include Chromium, Playwright, Python, OpenCV e YuNet. Il container `faces` è limitato a una CPU e 1 GiB di memoria. Le anteprime restano fuori da ChatGPT e vengono eliminate dal lotto all’approvazione o allo scarto.

## Archivio e importazione

| Ambito | Chi carica | Dove si usa |
| --- | --- | --- |
| Globale | Gestore abilitato agli inviti, con fonte e licenza | Tutti gli organizzatori |
| Personale | Organizzatore | Le sue partite |
| Di partita | Proprietario della partita | Solo quella partita |

Maschere e ritratti si possono disattivare o eliminare. La modifica vale per le prove future. Una prova già avviata mantiene i fotogrammi necessari per sospensione e ripristino. Puoi caricare le immagini manualmente oppure preparare proposte con Gestione personaggi. Il catalogo fotografico è inizialmente vuoto.

Si possono selezionare insieme fino a 25 immagini (JPEG, PNG o WebP, massimo 15 MB ciascuna e 100 MB totali) e un file JSON opzionale con le relative schede. L’organizzatore controlla ogni ritaglio e conferma la destinazione. Il seguente esempio descrive due file locali.

```json
[
  { "file": "base.png", "name": "Maschera della serata", "mask": true },
  {
    "file": "ritratto.jpg", "name": "Nome Cognome", "aliases": ["Soprannome"],
    "category": "Teatro", "era": "Anni 90", "nationality": "Italia",
    "difficulty": 3, "source": "Archivio personale", "license": "Uso autorizzato per la serata",
    "points": [[157,177],[323,177],[240,253],[240,317],[240,404]]
  }
]
```

I punti sono coordinate intere da 0 a 479 sul ritaglio. Il browser segnala possibili difetti di luce o dettaglio. Se il dispositivo dispone di rilevamento facciale locale puoi richiedere un suggerimento dei punti. Verifica sempre che sia presente un solo volto ben visibile e che i riferimenti siano allineati. I suggerimenti possono sbagliare, specialmente sulle maschere.

Le immagini con lo stesso nome, proprietario, tipo e ambito sono raggruppate. La scelta scarta i nomi già usciti nella partita, preferisce la difficoltà più vicina e usa tema e pubblico per ordinare i candidati. La difficoltà della prova facile, media o difficile corrisponde ai livelli 1, 3 o 5 dell'archivio. A parità di criteri l'ordine è casuale.

Con il [connettore personale aggiornato](../tools/plus/README.md) il piano ChatGPT valuta fino a 40 candidati, poi verifica la scelta. Al modello arrivano profilo, istruzioni, nomi, metadati di gioco e identificativi temporanei. Le immagini restano su MoscoGame. Questa opzione è disponibile in regia manuale. Se la selezione assistita fallisce, riprova oppure disattiva la selezione assistita per usare direttamente l’archivio. Se nessuna foto soddisfa i filtri la regia può cambiarli prima di riprovare.

## Regole della partita

Da **Regole delle prove pubbliche** imposta i valori predefiniti e, se serve, una regola specifica per Domande, Scova la parola, Morphing o musica. Le scelte si salvano con l’avvio della prova. Le prove di squadra mantengono le proprie regole.

| Impostazione | Intervallo | Nuova partita in regia |
| --- | --- | --- |
| Punti da sottrarre per errore confermato | 0–10 | 1 |
| Riaperture da saltare | 0–10 | 1 |
| Fase finale | 0–60 secondi | 10 |
| Riammissione nel finale | Sì / No | Sì |

Lo zero disattiva ciascuna penalità separatamente. La mancata risposta entro il tempo della squadra segue la procedura di verifica di un errore. Ogni prenotazione blocca l’avanzamento e il tempo della prova, anche nel finale. Dopo un errore concordato ogni squadra conferma **Riprendi**. Le pause e le riconnessioni non consumano riaperture. Se tutte le squadre risulterebbero escluse rientra quella esclusa da più tempo.

Nel morphing i secondi finali si aggiungono ai 4–60 fotogrammi. Negli altri giochi pubblici occupano gli ultimi secondi della durata ordinaria, al massimo l’intera prova. L'ingresso in **Ultima possibilità** può riammettere tutte le squadre una volta sola. I punti persi restano tali. Un nuovo errore nel finale applica di nuovo le penalità. Il suono sulla TV è facoltativo. A tempo esaurito si passa alla fine della prova senza assegnare punti aggiuntivi.

## Esercizio e collaudo

La migrazione è automatica. Il normale backup PostgreSQL comprende i ritagli normalizzati e i metadati. Proteggi anche i backup. Il browser invia solo il ritaglio RGB di 480 × 480 senza metadati EXIF. Il limite è 3.000 immagini per proprietario, circa 691 MB di pixel per 1.000 fotografie prima di compressione e indici. Conserva gli originali separatamente.

Il server usa cinque riferimenti indicati sul ritaglio, dieci punti di supporto stimati e otto ancoraggi fissi sul bordo. La forma cambia lungo tutta la sequenza. I colori cambiano più lentamente all’inizio e alla fine. Il primo e l’ultimo fotogramma mantengono i pixel dei ritagli. La preparazione è limitata a due sequenze concorrenti.

Per ogni sequenza tre thread dedicati calcolano e comprimono i fotogrammi in parallelo. Di norma il sistema operativo distribuisce il lavoro. I punti di controllo stimati restano nel ritaglio di 480 × 480 pixel.

Su Linux puoi vincolare i tre thread impostando `MOSCO_MORPH_CPUS` nel file `.env` di Compose e ricreando il servizio `game`. Verifica prima gli identificativi con `lscpu -e=CPU,SOCKET,CORE`. Inserisci tre numeri di CPU logiche separati da virgole, scegliendo tre coppie socket/core distinte. Entrambi i rendering simultanei usano lo stesso elenco, quindi lascialo vuoto per distribuire liberamente il carico. Se la configurazione è invalida, le CPU non sono consentite o la topologia non è verificabile, il servizio registra un avviso e usa la modalità automatica. Dopo una prova controlla `sudo docker compose logs --tail=200 game | grep 'Affinità verificata'` dalla directory di deploy. La voce `auto` indica un thread senza affinità verificata.

Il server salva i PNG in una tabella separata e consegna soltanto il fotogramma visibile. A fine prova elimina le immagini intermedie. La sequenza successiva sostituisce quella precedente. Il tempo di preparazione dipende dalle foto e dal processore.

I test automatici usano immagini sintetiche per verificare gli estremi pixel per pixel, la visibilità, i permessi, la prenotazione, le penalità, il finale, la selezione simulata e l’esclusione delle riserve. Per il collaudo dell’installazione verifica anche due ritratti autorizzati sulla TV fisica, la qualità delle transizioni e il tempo di preparazione con più partite attive.

### Conservazione, quote e diritti delle immagini

I nuovi ritratti sono memorizzati con compressione zlib senza perdita quando riduce la dimensione; quelli già presenti restano leggibili nel formato RGB originale. Limiti predefiniti: 300 ritratti e 128 MiB per proprietario, 3000 ritratti e 1024 MiB complessivi, configurabili con `MOSCO_PORTRAIT_MAX_OWNER`, `MOSCO_PORTRAIT_OWNER_MIB`, `MOSCO_PORTRAIT_MAX_TOTAL`, `MOSCO_PORTRAIT_TOTAL_MIB`. Le quote sono applicate anche all'approvazione dei lotti. I candidati temporanei hanno ulteriori limiti di 128 MiB per proprietario e 512 MiB globali. I fotogrammi e il resto del database occupano ulteriore spazio: monitorare il disco e prevedere margine per WAL e backup. Nessun ritratto già salvato viene eliminato per rientrare nella quota.

Le immagini con ambito **partita** vengono eliminate definitivamente insieme alla stanza, anche dalla pulizia automatica. Per tenere un'immagine oltre la partita, caricarla nell'archivio personale prima di eliminare la stanza. Il gestore può eliminare o disattivare le proprie immagini. Le copie nei backup seguono la politica di conservazione dell'installazione.

Prima di approvare una foto verificare la licenza, l'attribuzione, i diritti della persona ritratta e i vincoli sull'uso previsto. I ritagli e le trasformazioni da immagini CC BY-SA devono mantenere la licenza compatibile e indicare le modifiche, gli autori e le fonti. Scegliere una maschera con licenza compatibile. Le informazioni inserite in archivio vengono mostrate con la soluzione, non durante la prova; non equivalgono a una verifica legale automatica. Per foto globali non pubblicare immagini di cui non si dispone dei diritti.
