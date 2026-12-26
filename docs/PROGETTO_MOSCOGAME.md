# MoscoGame — progetto del gioco e architettura della piattaforma

**Versione:** 0.8\
**Data:** 18 dicembre 2026\
**Stato:** SVILUPPO AVVIATO · VERSIONE DI PROVA  
**Repository:** [littlefly1969/MoscoGame](https://github.com/littlefly1969/MoscoGame)  
L'utente ha autorizzato lo sviluppo e la pubblicazione nel repository. La prima versione giocabile è nella [PR #2](https://github.com/littlefly1969/MoscoGame/pull/2). Per avviarla consultare il [README](../README.md). Le funzionalità realizzate, le prove eseguite e le verifiche pendenti sono distinte nel [rapporto di collaudo](COLLAUDO.md). L'architettura descritta di seguito comprende anche obiettivi successivi alla versione di prova.

Le indicazioni marcate **Requisito** riprendono la richiesta. **Confermato** identifica le scelte esplicitamente precisate dall'utente nelle note; **Proposta** identifica le scelte ancora modificabili. La sezione 20 separa decisioni confermate e punti aperti. I valori indicativi e gli obiettivi prestazionali restano da validare e misurare, salvo quelli confermati, come il passo di morphing di 1 secondo e la penalità di 1 punto per una pausa respinta. La versione 0.3 integra le richieste del 13 dicembre: più partite indipendenti, autenticazione, sospensione persistente, verifiche di sicurezza, progettazione ESP32/ESP-IDF e APK TV. Il piano ChatGPT dichiarato dall'utente è **Plus**; il suo uso nella generazione resta soggetto alla verifica ufficiale dell'integrazione.

## 1. Visione del prodotto

**Requisito.** Creare una piattaforma multigioco di società, a squadre, utilizzabile in cloud, con giochi aggiungibili in modo modulare. **Confermato:** il gioco senza Internet è, per questa fase, soltanto una predisposizione architetturale; la sua realizzazione è rinviata. Il primo gruppo comprende giochi di parole in stile Taboo, disegno in stile Pictionary, domande e morphing. Seguiranno mimo, riconoscimento di canzoni e altre attività.

Il prodotto deve offrire una serata di gioco continua: ingresso rapido, squadre riconoscibili, alternanza dei turni, attività comuni con prenotazione, punti e penalità, carte adatte a tema e difficoltà, schermate diverse per chi conduce, chi gioca e chi guarda.

**Proposta.** Nome di lavoro MoscoGame; esperienza iniziale da salotto, con persone nella stessa stanza. L'architettura cloud permette di aggiungere partecipanti remoti, ma audio/video tra giocatori e parità competitiva su reti molto diverse richiedono una fase dedicata.

La prima versione usa una classifica semplice. Il motore dovrà poter ospitare in seguito tabellone, caselle, bonus, malus ed eventi che modificano il flusso.

### Risultato atteso della prima versione personale

- Un organizzatore autenticato può creare e gestire più partite indipendenti, scegliendo giochi, temi, difficoltà e regole.
- Una partita può essere sospesa, conservata sul server e ripresa dopo la chiusura dell'app o un riavvio controllato.
- Le squadre aperte possono giocare senza un elenco completo. Per la rotazione si inserisce la formazione, includendo i giocatori senza telefono. Chi usa il proprio telefono entra con QR o codice e sceglie una squadra.
- Un'app TV installabile come APK sui dispositivi Android TV e Fire OS supportati mostra attività pubblica, timer, prenotazione e classifica.
- La regia può controllare tutte le squadre da un solo telefono. In alternativa ogni squadra designa un telefono ufficiale per le prenotazioni. Gli altri telefoni mostrano i contenuti consentiti al partecipante; il gioco definisce le eventuali azioni specifiche dell'esecutore, come il disegno.
- Ogni gioco ha il proprio archivio, inizialmente vuoto. Dove consentito la regia può scegliere la generazione AI guidata per la prova imminente. La fonte resta quella selezionata.
- La partita iniziale è online. Dominio e contratti mantengono la possibilità di un successivo server locale per il gioco senza Internet.
- I futuri pulsanti ESP32 si collegano allo stesso sistema di prenotazione dei telefoni.

## 2. Requisiti e confini iniziali

| ID | Requisito | Prima destinazione |
| --- | --- | --- |
| R01 | Backend C#/.NET, database PostgreSQL, frontend React | Fondazione |
| R02 | PWA installabile sui dispositivi compatibili | Fondazione e verifica browser |
| R03 | Moduli di gioco separati dal motore generale | Fondazione |
| R04 | Squadre, partecipanti, amministratore e visibilità differenziata | Prima partita completa |
| R05 | Attività di squadra e attività comuni con prenotazione | Prima partita completa |
| R06 | Guadagno/perdita punti e ricompensa maggiore alla squadra di turno | Prima partita completa |
| R07 | Archivi per gioco e generazione AI guidata per le prove compatibili | Nessun mazzo iniziale o cambio automatico di fonte |
| R08 | Generazione con il piano ChatGPT Plus personale attraverso un flusso ufficiale idoneo | Prova di idoneità, consenso e richiesta completata; nessuna password OpenAI gestita dall'app |
| R09 | Eventuale collegamento futuro ad altri modelli tramite API | Fuori dal flusso di gioco attuale |
| R10 | Predisposizione del futuro gioco senza Internet su più dispositivi | Confini architetturali ora; implementazione e collaudo offline futuri |
| R11 | APK TV per Android TV e Fire TV Stick con Fire OS | Prova iniziale, telecomando, associazione sicura e build firmata; Vega OS distinto |
| R12 | ESP32 generico, un pulsante e buzzer, firmware Espressif ESP-IDF | Progettazione ora; pin, target, batteria e compilazione specifica successivi |
| R13 | Qualità industriale: sicurezza, test, ripristino, osservabilità | Progressiva, con criteri di accettazione |
| R14 | Difficoltà, argomenti e AI dinamica | Configurazione iniziale; adattamento sperimentale |
| R15 | Matrice di visibilità configurabile e versionata per ciascun gioco | Fondazione e moduli |
| R16 | Verdetto automatico per le prove pubbliche, accordo fra squadre per le prove di squadra | Prima partita completa |
| R17 | Telefono ufficiale, tempi per gioco ed esclusione temporanea configurabile | Prima partita completa |
| R18 | Pausa immediata con maggioranza stretta; annullamento unanime | Prima partita completa |
| R19 | N partite concorrenti, ognuna con proprietario e dati isolati | Fondazione; capacità finita configurabile e misurata |
| R20 | Creazione/avvio da utente identificato e autenticazione di tutte le azioni | Fondazione, inclusi hub, TV e dispositivi |
| R21 | HTTPS/WSS, autorizzazioni e verifiche DAST/penetration test | Requisiti dalla progettazione; prove prima del rilascio |
| R22 | Sospensione persistente e ripresa della partita | Prima partita completa |
| R23 | ESP32 con modalità risposta, buzz/prenotazione e timer; Wi-Fi/Bluetooth | Contratti e confronto delle architetture da subito |
| R24 | Backend .NET 10 LTS e frontend React con client TV dedicato | Stack mantenuto; contenitore APK da collaudare |

**Terminologia.** Si intende **PWA**, Progressive Web App: applicazione web installabile sui browser compatibili, con risorse disponibili localmente. La PWA è la parte client; il coordinamento di una partita richiede comunque un'autorità di gioco.

**Fuori dal primo rilascio:** funzionamento multiplayer senza Internet, prenotazione da tutti i telefoni, tabellone articolato, pagamenti, marketplace di moduli, streaming audio/video, matchmaking pubblico, app native complete per telefoni, generazione di immagini/video durante il conto alla rovescia e produzione definitiva dei dispositivi. Il connettore AI personale locale è una sperimentazione distinta dalla futura partita offline.

## 3. Attori, account, dispositivi e visibilità

### 3.1 Attori della prova

**Confermato.** Ogni gioco distingue la squadra che svolge la prova, i suoi componenti e una o più squadre avversarie con i rispettivi componenti. Nelle prove pubbliche tutte competono; restano distinguibili la squadra di turno e quella che ha prenotato o vinto.

L’**esecutore** descrive, disegna, mima o articola una frase per l’intera squadra. I compagni provano a indovinare a voce. Nelle prove pubbliche il caposquadra di turno dà il via e poi può giocare come gli altri.

Identità permanente, squadra, ruolo nella prova e dispositivo sono distinti. Un telefono ufficiale non riceve automaticamente tutti i segreti: vede ciò che il ruolo del suo utilizzatore può conoscere.

| Attore o dispositivo | Capacità |
| --- | --- |
| Amministratore della piattaforma | Configura installazione, contenuti, connettori e utenti |
| Organizzatore della partita | Crea stanza, assegna squadre e ruoli, imposta giochi e profili |
| Squadra di turno / che svolge la prova | Partecipa come unità, tramite i propri componenti |
| Componenti della squadra | Vedono i contenuti previsti dal ruolo e dal gioco |
| Esecutore della prova | Svolge l'azione assegnata e riceve l'eventuale contenuto riservato |
| Squadre avversarie e componenti | Vedono i contenuti autorizzati. Nelle prove di squadra possono partecipare alla verifica dell'esito |
| Squadra interessata dall'esito | Accetta o contesta la proposta nelle prove che richiedono un accordo |
| Telefono ufficiale di squadra | Prenotazione, avvio delle prove pubbliche, gestione della formazione e conferme avversarie |
| Altri telefoni | Consultazione secondo matrice e comandi di esecuzione quando tocca al proprietario del telefono |
| Display TV | Riceve la vista pubblica della partita |
| Pulsante ESP32, futuro | Dispositivo associato alla squadra con capacità di prenotazione da collaudare |

Il server valuta le risposte delle prove pubbliche. L'accordo fra le squadre riguarda Parole vietate, Disegno, Lettura delle labbra e Mimo. Le votazioni di pausa e di annullamento hanno regole proprie, descritte nella sezione 5.

**Identità confermata:** chi crea o avvia una partita deve avere un account autenticato. Ogni partecipante può entrare con un account oppure da ospite con QR o codice della partita, soprannome e sessione limitata alla stanza per 24 ore. Il rientro è possibile dallo stesso browser finché resta attiva la sessione. Dopo l’avvio non si accettano nuovi ingressi. Uscire esplicitamente fa perdere il posto come ospite. Il profilo persistente di squadra e gli eventuali account squadra restano distinti dall'identità dell'organizzatore.

### 3.2 Partecipanti, turni e autorizzazioni

In sala d’attesa la regia sceglie la composizione delle squadre e la gestione dei comandi. Le due scelte sono indipendenti.

- **Squadre aperte** (`turnMode=team`, predefinito per le nuove partite). Basta registrare la squadra e, con i telefoni ufficiali, il caposquadra. Gli altri giocatori possono arrivare o andare via liberamente. A ogni turno si sceglie a voce chi esegue la prova. Il server lascia vuoto `executorId`, anche nella cronologia.
- **Formazione definita** (`turnMode=auto`). Partecipano alla rotazione tutte le persone presenti, caposquadra compreso. Il server dà precedenza a chi ha eseguito meno prove, poi a chi aspetta da più tempo. Per Disegno, Mimo, Lettura delle labbra e Parole vietate servono almeno due presenti nella squadra di turno. Prima di avviare un tabellone che include queste prove il server controlla tutte le squadre.

Con la formazione definita la regia gestisce tutte le squadre e ogni caposquadra gestisce la propria. Si può aggiungere per nome una persona senza telefono (`addPlayer`), segnarla assente o riammetterla (`availability`), anche durante la partita. Il giocatore senza telefono non ha una sessione e non può fare da telefono ufficiale o foglio digitale. Solo la regia può rimuoverlo in sala d’attesa con `removePlayer`. Il laboratorio conserva i posti simulati.

Prima del via la regia e il caposquadra di turno possono cambiare esecutore (`changeExecutor`). Se l’esecutore viene segnato assente, il server sceglie un sostituto. Se manca un compagno, il tabellone attende la correzione della formazione e il comando **Riprova**. In manuale basta ripristinare il numero di presenti. A prova avviata le modifiche alla formazione valgono per i turni successivi.

Per segnare assente un caposquadra bisogna prima trasferire il ruolo. La regia o il caposquadra possono farlo anche in attesa del via. Il trasferimento cancella la conferma della squadra interessata. Se il nuovo telefono ufficiale era stato scelto come foglio per Disegno, il disegnatore deve scegliere di nuovo il supporto e dare il via.

Con `controlMode=officials` ogni squadra usa un telefono ufficiale. Con `controlMode=organizer` il server invia esclusivamente al proprietario i comandi consentiti per ciascuna squadra in `teamActions`. Il proprietario dichiara `teamId` per ogni azione delegata. Il server verifica fase e autorizzazioni per quella squadra e registra come autore il proprietario. Anche le conferme avversarie e i voti descritti nel seguito passano dalla regia. I telefoni facoltativi possono seguire la partita e uno può fungere da foglio per Disegno.

Per le prove di squadra `controllerId` indica il telefono da usare. Con formazione definita chi esegue la prova preme **Sono io, sono pronto!** sul proprio telefono, quando disponibile. In mancanza di un telefono personale usa quello del caposquadra o, con **Solo regia**, quello dell’organizzatore. Con squadre aperte si usa lo stesso telefono condiviso e basta premere **Avvia prova**.

La sola regia non vede la soluzione in corso. Se l’organizzatore è anche caposquadra avversario, il suo telefono riceve le informazioni di verifica previste per quel ruolo. Sul [telefono della regia in prestito](../README.md#passare-il-telefono-per-una-prova-di-squadra) si apre una vista riservata all’esecutore. **Nascondi** chiude l’accesso e ricaricare la pagina fa perdere la chiave. Gli archivi dell’account restano accessibili e mostrano le soluzioni.

### 3.3 Una matrice configurabile per ciascun gioco

**Confermato:** ogni modulo dispone della propria matrice di visibilità, facilmente modificabile a seguito delle prove. Non basta una matrice globale uguale per tutti.

Le righe identificano contenuti; le colonne identificano relazioni e ruoli: esecutore, compagni, squadra di turno, squadra prenotata, avversarie e loro componenti, TV. Le condizioni possono dipendere dalla fase: preparazione, esecuzione, risposta, verifica o attività chiusa.

**Proposta tecnica:** un profilo di visibilità dichiarativo e versionato, modificabile dalla configurazione del gioco senza riscrivere le regole del motore. Ogni partita usa una versione precisa; le modifiche sperimentali entrano in vigore all'avvio di un'attività successiva, con anteprima dei destinatari. Un cambiamento non può ritirare informazioni già viste.

Le matrici della sezione 6 descrivono i profili iniziali. In Parole vietate vedono la carta completa chi descrive e i capisquadra avversari. In **Configurazione del gioco** la regia può modificare la visibilità per gli avversari prima di creare la partita.

Il backend costruisce la vista autorizzata per destinatario e fase. URL, nomi file, miniature, log e cache seguono le stesse regole. Il profilo di visibilità non può concedere accesso a credenziali AI o dati amministrativi. Anche un accesso autenticato resta limitato alle sole partite e operazioni autorizzate.

### 3.4 Organizzatore che gioca

L'organizzatore può essere un partecipante. La sua vista di gioco segue le autorizzazioni del ruolo. Chi ha accesso al database o prepara i mazzi può conoscere i contenuti prima della partita.

### 3.5 Login al gioco e autenticazione delle superfici

**Confermato:** tutte le funzioni operative richiedono un'identità autorizzata. Sono pubblici soltanto gli elementi necessari all'accesso e le risorse applicative che non contengono dati di partita.

**Proposta:** account MoscoGame per l'organizzatore con username/email e password tramite un sistema consolidato, come ASP.NET Core Identity, con hash delle password, recupero sicuro e MFA per ruoli privilegiati. Un eventuale provider esterno è un collegamento separato.

Le credenziali MoscoGame non sono le credenziali ChatGPT. L'accesso a OpenAI avviene sulla pagina ufficiale del provider mediante il flusso autorizzato; MoscoGame non raccoglie né conserva la password OpenAI.

Ogni stanza ha un proprietario e una lista di ruoli. Ogni telefono, TV, ESP32 o gateway riceve soltanto le capacità necessarie alla partita assegnata. Inviti e codici di abbinamento sono limitati nel tempo, revocabili e soggetti a limiti sui tentativi. Alla TV si assegna una sessione di sola visualizzazione, non l'account dell'organizzatore.

### 3.6 Risorse personali dell’organizzatore

In **Regia → Le mie risorse** l’organizzatore registra le proprie TV e i pulsanti ESP32. L’assegnazione riguarda una sola partita alla volta. Scollegare libera il dispositivo mantenendo la registrazione. Revocare invalida la credenziale e richiede una nuova registrazione. Il codice TV a schermo dura tre minuti e serve solo all’abbinamento iniziale. La credenziale permanente non scade sul server. Il browser o la WebView conserva un cookie rinnovato con l’uso, da riassociare se cancellato o dopo un anno di inattività. Una TV può continuare a mostrare il risultato finale finché viene riassegnata. Un browser occasionale può abbinarsi per una sola partita.

Il pulsante fisico sostituisce la prenotazione dal telefono finché è assegnato alla squadra. La regia lo può scollegare in caso di guasto. Il telefono ufficiale resta necessario per le soluzioni scritte.

Il [connettore ChatGPT personale](../tools/plus/README.md) è facoltativo e revocabile. L'organizzatore può collegare il piano sul proprio server o usare il connettore sul PC. Configura il collegamento in **Carte e archivi → Configurazione AI** e sceglie separatamente la fonte di ciascuna prova.

## 4. Struttura della partita e flusso generale

### 4.1 Oggetti di gioco

- **Partita:** stanza con squadre, profili, classifica e stato persistente.
- **Turno di squadra:** opportunità assegnata dalla rotazione generale.
- **Attività/prova:** evento di un modulo, riservato alla squadra corrente oppure pubblico.
- **Carta:** contenuto versionato scelto per l'attività.
- **Finestra di prenotazione:** singola apertura alle squadre ammesse, numerata all'interno dell'attività.
- **Tentativo:** prenotazione e risposta di una squadra.
- **Proposta di esito:** dichiarazione di successo o errore nelle prove di squadra, con proponente e squadra interessata.
- **Accordo:** accettazione della proposta corrente da parte della squadra interessata.
- **Consultazione:** votazione di pausa, annullamento o raccolta dei Riprendi, con regola propria.
- **Movimento punti:** variazione motivata, confermata una sola volta.

**Distinzione confermata:** saltare la prossima finestra di prenotazione nella stessa attività non significa saltare il successivo turno di squadra.

### 4.2 Flusso della partita

1. Il server prepara gioco, ruoli, visibilità e tempi. Nelle prove pubbliche il via spetta al caposquadra di turno o alla regia con **Solo regia**. Sul tabellone si può richiedere anche la conferma di tutte le altre squadre.
2. Nelle prove di squadra la carta rimane coperta fino alla fine del conto alla rovescia. L’esecutore dà il via dal telefono indicato nella sezione 3.2, sia sul tabellone (`boardReady`) sia in manuale (`teamReady`). Il tempo di gioco inizia quando si scopre la carta.
3. Nelle prove pubbliche a prenotazione il telefono ufficiale della squadra che ha prenotato scrive la risposta. Il server la valuta subito. Se è corretta assegna i punti e chiude la prova. Dopo un errore o lo scadere del tempo di risposta applica la penalità e riapre le prenotazioni dopo 1,5 secondi.
4. In **Metti in ordine** ogni telefono ufficiale può consegnare una sequenza. Il server assegna i punti alla chiusura, quando tutte le squadre hanno risposto o il tempo è scaduto.
5. A fine prova la rotazione prosegue indipendentemente da chi ha segnato. La regia può ripetere una prova pubblica alle condizioni della sezione 4.4.

### 4.3 Stati della prova pubblica progressiva

```mermaid
stateDiagram-v2
    [*] --> Preparazione
    Preparazione --> InCorso: avvio
    InCorso --> Risposta: prenotazione assegnata
    Risposta --> Chiusa: risposta corretta
    Risposta --> Avviso: errore o risposta scaduta
    Avviso --> InCorso: ripresa automatica dopo 1,5 s
    InCorso --> Chiusa: tempo totale esaurito
    Chiusa --> [*]
```

Alla prenotazione si fermano il tempo totale e la progressione dei contenuti. Parte il tempo di risposta. Dopo un errore, durante l'avviso, i tempi di gioco restano fermi e la soluzione rimane nascosta. Nella prova musicale il tempo di risposta parte alla conferma della pausa audio e il tempo di gioco riparte solo quando il lettore conferma la riproduzione.

Il diagramma mostra il percorso normale. Un annullamento approvato da tutte le squadre conduce a uno stato terminale dedicato. Una richiesta di pausa sospende lo stato corrente e conserva i tempi, senza introdurre una nuova finestra di prenotazione.

### 4.4 Selezione attività e fine partita

**Proposte iniziali:**

- Selezione ponderata dei moduli, con limiti alle ripetizioni consecutive.
- Bilanciamento del numero e difficoltà delle prove di squadra/pubbliche tra le squadre.
- Sequenza e seed registrati; carte e ordine futuro restano sul server.
- Carte non ripetute nella partita; esaurimento segnalato alla regia.
- Fine dopo un numero configurabile di giri completi; varianti a tempo o punteggio successive.
- Classifica ex aequo in caso di parità, oppure spareggio pubblico opzionale.

Il numero di squadre di riferimento è almeno due. La fine dell'attività non viene mai provocata dall'esclusione cumulativa di tutte le squadre. Le attività possono comunque chiudersi per successo, scadenza del tempo totale o annullamento unanime.

#### Ripetere una prova pubblica

In **fine prova** (`roundEnd`) solo la regia può scegliere **Ripeti prova** (`repeat`) prima del passaggio al turno successivo. Il comando è disponibile per i sette giochi a prenotazione e per **Metti in ordine**. Una votazione di annullamento in corso lo blocca. La partita conclusa resta chiusa.

La ripetizione apre il turno successivo con lo stesso gioco e una nuova carta della fonte scelta. Il numero del turno aumenta e la squadra cambia secondo la rotazione normale. Sul tabellone la scelta della regia sostituisce il gioco previsto per quel solo turno. I punti già assegnati restano validi. Il server azzera le risposte, le prenotazioni e le esclusioni della prova precedente. Sul tabellone ripartono la preparazione, le conferme dei telefoni ufficiali e il conto alla rovescia. La cronologia conserva entrambe le prove.

### 4.5 Più partite, sospensione e ripresa

**Confermato:** il sistema gestisce **N partite**, contemporanee o sospese, con organizzatore identificato e dati indipendenti. N è un limite di capacità configurato e misurato, non una promessa di risorse infinite. Un utente può possedere più partite; un comando opera sempre su una partita esplicita e autorizzata.

Stati persistenti proposti della partita: Bozza, Pronta, In corso, Sospesa, Conclusa, Annullata. Lo stato della partita contiene le attività e i loro orologi; non si perde chiudendo la finestra del browser.

La sospensione conserva almeno: proprietario e ruoli, squadre, turno, modulo/carta/profilo versionati, punteggi, movimenti, finestre saltate, prenotazione assegnata, tempi residui, stato e fotogramma dei media, disegno, proposte e voti già confermati.

**Proposta operativa:** il proprietario o un delegato autorizzato può salvare e sospendere la sessione con un'operazione amministrativa esplicita e registrata. Questa funzione serve a interrompere una serata e riprenderla più tardi. È distinta dalla pausa competitiva della sezione 5: non cancella penalità, non cambia l'esito di una votazione e non attribuisce punti.

Il server conferma la sospensione solo dopo il commit del checkpoint e impedisce nuove azioni di gioco mentre la sessione è sospesa. Per riprendere: autentica il richiedente, verifica i permessi, ricarica una versione compatibile dei moduli, rinnova le sessioni dei dispositivi se necessario e ottiene la proprietà esclusiva della partita.

Orologi e media ripartono dai valori salvati. Una proposta in attesa resta in attesa; i consensi non sono inventati dal ripristino. Le prove progressive rispettano i Riprendi di tutte le squadre. Non possono esistere due riprese attive della stessa partita o duplicazioni dei punti dopo un arresto.

## 5. Valutazione, prenotazioni, punti e controllo dei tempi

### 5.1 Chi decide

| Operazione | Chi la avvia | Chi decide |
| --- | --- | --- |
| Risposta a una prova pubblica con prenotazione | Telefono ufficiale della squadra prenotata | Il server al momento dell'invio o allo scadere del tempo di risposta |
| Metti in ordine | Ogni telefono ufficiale consegna la propria sequenza | Il server alla chiusura |
| Esito di una prova di squadra | Esecutore, oppure un caposquadra avversario per le violazioni in Parole vietate | Conferma della controparte secondo le regole del gioco |
| Annullamento | Un'avversaria della squadra interessata | Tutte le squadre, inclusa quella interessata |
| Pausa | Qualsiasi squadra | Maggioranza stretta delle squadre |
| Ripresa dopo una pausa approvata | Telefoni ufficiali | Tutti confermano **Riprendi** |

Le soglie non sono intercambiabili. Una squadra temporaneamente non ammessa a prenotare continua a partecipare ai consensi richiesti.

### 5.2 Verdetto automatico e accordo tra squadre

Il server valuta automaticamente **Domande**, **Indovina cosa disegno**, **Scova la parola**, **Indovina la canzone**, **Ghigliottina**, **Morphing** e **Indovina chi sono**. Le regole di confronto sono nella sezione 6.7. Una risposta corretta chiude subito la prova e assegna i punti. Un errore o la scadenza del tempo di risposta producono un avviso di 1,5 secondi (`feedback`). TV e telefoni mostrano la squadra interessata e il tipo di errore. Restano nascosti sia il testo inviato sia la soluzione. Il server riapre da solo le prenotazioni e riprende la prova dal punto interrotto.

In **Parole vietate**, **Disegno**, **Lettura delle labbra** e **Mimo** la squadra risponde a voce. Chi esegue la prova preme **Indovinato**. Per impostazione predefinita il server ferma il tempo e attende la conferma di un caposquadra avversario. Con **Solo regia** è l’organizzatore a registrare le decisioni. La configurazione permette di disattivare la conferma.

Per Disegno, Lettura delle labbra e Mimo il telefono dei capisquadra avversari mostra la soluzione durante la verifica. **Conferma** chiude la prova e assegna i punti. **Rifiuta** riapre la stessa carta con il tempo residuo e nasconde la soluzione agli avversari. In Parole vietate si applica la procedura per le violazioni descritta nella sezione 6.1.

Ogni proposta conserva proponente, squadra interessata, versione, risultato, motivazione ed eventuale accettazione. La regia può gestire la partita senza attribuire arbitrariamente il risultato di una prova.

### 5.3 Prenotazione e tempo di risposta

**Confermato:**

- Prenota soltanto il telefono ufficiale associato alla squadra. Gli altri telefoni non possono inviare una prenotazione valida, neppure chiamando direttamente l'API.
- L'opzione con tutti i componenti abilitati è futura.
- Il sistema deve cercare la massima precisione possibile nell'individuare chi ha premuto per primo.
- Il tempo di risposta è configurabile per **tipo di gioco**, separatamente dal tempo totale della prova.
- Alla prenotazione si fermano timer totale e progressione dell'attività; parte soltanto il tempo di risposta.
- La durata totale non deve essere consumata dalla finestra di risposta nel morphing.

Il server apre una finestra identificata e assegna la prima prenotazione valida in modo atomico. Registra l'ordine osservabile con il massimo dettaglio consentito dall'infrastruttura. Il feedback di vittoria su telefono e TV segue l'assegnazione del server.

**Limite da verificare:** l'ordine fisico delle pressioni può differire dall'ordine di ricezione per la latenza. La misura iniziale usa l'ordine autorevole di ricezione; i timestamp client sono diagnostici e non decidono da soli il vincitore. Gli ESP32 saranno valutati per migliorare precisione e uniformità, senza presumere un miglioramento già misurato.

La scadenza del tempo di risposta vale come un errore. La scadenza del tempo totale chiude invece la prova senza penalità aggiuntive.

### 5.4 Esclusione temporanea e riapertura delle prenotazioni

La regia può configurare da 0 a 10 finestre di esclusione per un errore nella stessa prova. Con il valore 1 la squadra che sbaglia nella finestra k salta la k+1 e può tornare nella k+2. Una sospensione o un voto di pausa non consumano finestre.

Il server garantisce che almeno una squadra possa prenotare. Se tutte risulterebbero escluse, riammette quella esclusa da più tempo. Se la regia ha abilitato la riammissione nella fase finale, all'ingresso in quella fase vengono azzerate le esclusioni già maturate.

L'avviso di errore termina automaticamente. Il pulsante **Riprendi** serve dopo una pausa approvata. Il pulsante **Sono pronto** riguarda l'avvio di una prova sul tabellone automatico.

### 5.5 Pausa: arresto immediato e maggioranza stretta

Una squadra preme il pulsante di pausa. Il server congela immediatamente il timer interessato al valore corrente e arresta la progressione dell'attività. Non aspetta l'esito della votazione. Se è in corso una finestra di risposta, **proposta operativa**: congelare anche quel timer, così il fermo non produce un errore per timeout.

Ogni squadra esprime un voto. Serve più della metà del totale delle squadre:

| Squadre totali | Consensi necessari |
| --- | --- |
| 2 | 2 |
| 3 | 2 |
| 4 | 3 |
| 5 | 3 |
| 6 | 4 |

**Proposta operativa:** la squadra proponente conta come un consenso; il denominatore comprende tutte le squadre della partita, non soltanto i dispositivi connessi. Si registra un solo voto per squadra.

- Se si raggiunge la maggioranza stretta, la pausa è approvata e il timer rimane fermo.
- Se la proposta viene respinta, la squadra proponente perde **1 punto**.
- Dopo il rifiuto, il timer riparte **dal valore congelato**, senza sottrarre il tempo della votazione.
- Il rifiuto conclude quella richiesta e produce al massimo un movimento di penalità, anche se il messaggio viene ripetuto.

Dopo una pausa approvata ogni squadra deve premere **Riprendi**, comprese quelle temporaneamente escluse dalla prenotazione. Il gioco riparte quando tutte hanno confermato.

### 5.6 Annullamento dell'attività

**Confermato:** una squadra avversaria propone l'annullamento e devono accettare **tutte le squadre**, inclusa quella che ha svolto o vinto la prova. La maggioranza stretta non basta.

La richiesta identifica attività e motivo. Senza tutte le accettazioni non esiste un annullamento confermato; la richiesta è distinta dalla pausa e non ne eredita automaticamente né l'arresto dei timer né la penalità di 1 punto.

Un annullamento unanime chiude la prova e compensa i punti e le penalità di risultato di quella prova. Rimangono le penalità per le pause respinte. Se la regia aveva scelto **Ripeti prova**, l'annullamento riguarda soltanto la ripetizione corrente. I punti del turno precedente restano validi.

### 5.7 Punteggi

| Evento | Effetto |
| --- | --- |
| Parole vietate | +1 per una carta indovinata, −1 per una violazione confermata, 0 per un salto |
| Disegno, Lettura delle labbra e Mimo | +3 alla squadra di turno in caso di successo |
| Risposta corretta a una prova a prenotazione, escluso Indovina chi sono | +3 alla squadra di turno, +2 a un’altra squadra |
| Indovina chi sono, incluse le canzoni dagli indizi | Da +5 con un solo indizio visibile a +1 con cinque indizi, in base al momento della prenotazione |
| Metti in ordine | +3 a ogni squadra con l’ordine esatto, 0 per risposta errata o mancante |
| Risposta errata o scaduta dopo una prenotazione | −1 di base, penalità configurabile da 0 a 10 punti e possibile esclusione temporanea |
| Pausa respinta | −1 alla squadra proponente |
| Tempo totale esaurito senza soluzione | Nessun punto aggiuntivo |

Sono ammessi punteggi negativi.

Il motore conserva un registro dei movimenti con motivo, squadra, attività, tentativo/procedura e autore. Le rettifiche aggiungono compensazioni collegate agli originali. Nessun accordo, rifiuto o annullamento ripetuto in rete può produrre due volte lo stesso effetto.

### 5.8 Esempio con due squadre

In **Domande** A è di turno. La regia ha impostato un punto di penalità e una finestra di esclusione. B prenota e sbaglia. Il server toglie subito un punto a B, mostra l'avviso per 1,5 secondi e riapre le prenotazioni alla sola A. Se A risponde correttamente guadagna tre punti. Se A sbaglia, perde un punto e alla riapertura successiva potrà prenotare B.

Dopo la chiusura, se la regia sceglie **Ripeti prova**, tocca a B con una nuova domanda. B può quindi guadagnare tre punti e A due.

## 6. Moduli iniziali e matrici di visibilità

Le matrici seguenti descrivono profili iniziali configurabili. “Dopo chiusura” significa soltanto quando il segreto non verrà riutilizzato per ulteriori tentativi. L'esecutore è un ruolo distinto; nelle prove pubbliche collettive può essere assente.

| Modulo | Modalità iniziale | Contenuto | Tempo totale indicativo |
| --- | --- | --- | --- |
| Parole vietate, stile Taboo | Di squadra | Parola obiettivo, 5 vietate, tema e difficoltà | 60 s, più carte |
| Disegno, stile Pictionary | Di squadra | Soggetto e criteri di accettazione | 90 s, una carta |
| Lettura delle labbra | Di squadra | Una frase da articolare senza voce | 60 s |
| Scova la parola | Pubblica | Indizio e frase nascosta | 60 s, risposta 20 s |
| Domande | Pubblica | Domanda, soluzione, varianti, spiegazione e fonti necessarie | 30 s |
| Morphing | Pubblica | Maschera con il cappuccio rosso e foto dei Personaggi approvati | 4–60 secondi più l'eventuale tempo finale |
| Indovina cosa disegno | Pubblica | Disegno progressivo già approvato | 30 s |
| Indovina la canzone | Pubblica | Brano da riconoscere | 30 s |
| Ghigliottina | Pubblica | Cinque parole da collegare | 60 s |
| Indovina chi sono | Pubblica | Cinque indizi progressivi | 50 s |
| Mimo | Di squadra | Azione da mimare | 60 s |
| Metti in ordine | Simultanea | Quattro elementi da ordinare | 45 s |

**Confermato:** tempo di risposta configurabile per tipo di gioco; per il morphing il passo è **1 secondo per immagine**. I tempi totali della tabella sono proposte.

### 6.1 Parole vietate

Chi descrive vede subito la soluzione e le parole vietate. Evita anche le parole derivate dalla soluzione. I compagni indovinano a voce. La verifica spetta ai giocatori.

| Telefono o schermo | Durante il turno | Comandi della carta |
| --- | --- | --- |
| Esecutore | Carta completa e tempo | Indovinato, Salta, Accetta errore, Rifiuta |
| Compagni, incluso il telefono ufficiale se distinto dall’esecutore | Solo tempo | Nessuno |
| Telefono ufficiale di ogni avversaria | Carta completa e tempo | Conferma, Sbagliato, Riproponi errore, Ritira e riprendi |
| Altri componenti delle avversarie | Solo tempo | Nessuno |
| Regia in partita | Tempo e stato della prova | Con **Solo regia** registra le decisioni comunicate a voce |
| TV | Tempo e stato della prova, eventuale soluzione precedente | Nessuno |

Quando la regia presta il telefono a chi descrive, l’esecutore lo tiene fino alla fine del turno e raccoglie le conferme degli avversari. La vista riservata mostra la carta corrente mentre il tempo scorre.

**Indovinato** ferma il tempo e, con le regole iniziali, attende la conferma di un caposquadra avversario. La conferma vale +1 e rende pubblica la parola indovinata. **Salta** cambia subito carta a tempo in corso, senza consenso né variazioni di punteggio. Il limite per turno è configurabile da 0 a 10, con 3 come valore iniziale.

**Sbagliato** ferma il tempo anche quando è appena stato proposto un successo. Se chi descrive accetta, la squadra perde un punto. Se rifiuta, la squadra che ha segnalato può riproporre l’errore o ritirarlo per riprendere la stessa carta senza penalità. Il tempo resta fermo fino alla decisione. Dopo l'accordo si pesca un'altra carta dai mazzi selezionati e riparte il tempo residuo. Se le carte utilizzabili finiscono, il turno termina. Il tabellone conserva almeno una carta per ciascun turno di Parole vietate ancora da giocare. Alla scadenza la carta rimasta irrisolta resta segreta.

### 6.2 Disegno

In **Disegno** può disegnare anche il caposquadra. Il supporto predefinito è carta e penna. Se la configurazione consente il foglio digitale, il disegnatore può scegliere il telefono di un partecipante di qualsiasi squadra. Sono esclusi dal ruolo di foglio i telefoni dei capisquadra e, con **Solo regia**, il telefono dell’organizzatore. Il server impedisce di promuovere a caposquadra chi presta il telefono durante la prova.

Alla fine del conto alla rovescia il soggetto appare solo sul telefono dell’esecutore. Il foglio digitale permette di disegnare, annullare un tratto o cancellare tutto. La TV mostra il disegno. Se il telefono scelto è quello dell’esecutore, il primo tratto nasconde il soggetto.

La squadra risponde a voce. Prima della scadenza il disegnatore può premere **Indovinato**. Il server ferma il tempo e il disegno. La prima conferma di un caposquadra avversario chiude la prova e assegna 3 punti. Un rifiuto riapre la stessa prova con il tempo residuo e i tratti esistenti. Se nessuno segnala una risposta in tempo la prova si chiude senza punti.

### 6.3 Domande

Il telefono ufficiale della squadra che ha prenotato scrive la risposta. Il server la confronta con la soluzione e le varianti ammesse e applica il punteggio.

| Contenuto | Squadra di turno | Squadra prenotata | Altre squadre e componenti | TV |
| --- | --- | --- | --- | --- |
| Domanda | Sì | Sì | Sì | Sì |
| Soluzione e varianti canoniche | Dopo chiusura | Dopo chiusura | Dopo chiusura | Dopo chiusura |
| Tempo totale / tempo di risposta | Sì | Sì | Sì | Sì |
| Esito corretto, errore o tempo di risposta scaduto | Sì | Sì | Sì | Sì |

Le colonne possono sovrapporsi. Dopo un errore il testo inviato resta nascosto anche alla regia. Il confronto avviene sul server di gioco senza richiedere un giudizio all'AI.

### 6.4 Morphing di volti

**Meccanica confermata dall'utente, già sperimentata in un'altra prova:**

1. Si parte dalla maschera con il cappuccio rosso.
2. Una sequenza di immagini trasforma progressivamente la maschera nella fotografia di una scheda Personaggi approvata.
3. Si avanza di **un'immagine ogni secondo**.
4. Quando una squadra ottiene la prenotazione, si congelano **sia il morphing sia il timer totale** al valore corrente.
5. Parte soltanto il tempo di risposta configurato per il morphing.
6. Il telefono ufficiale scrive il nome. Una risposta corretta assegna i punti e chiude la prova.
7. Dopo un errore o una mancata risposta il server applica la penalità e l'eventuale esclusione temporanea.
8. Dopo l'avviso di 1,5 secondi, il tempo residuo e la sequenza ripartono automaticamente dal punto congelato, senza accelerare le immagini.

| Contenuto | Squadra di turno | Squadra prenotata | Altre squadre e componenti | TV |
| --- | --- | --- | --- | --- |
| Immagine corrente autorizzata | Sì | Sì | Sì | Sì |
| Immagini future / volto finale non ancora raggiunto | No | No | No | No |
| Nome/soluzione del soggetto | Dopo chiusura | Dopo chiusura | Dopo chiusura | Dopo chiusura |
| Timer, prenotazione e avviso di errore | Sì | Sì | Sì | Sì |
| Risposta errata inviata da una squadra | No | No | No | No |

Il profilo di visibilità può essere modificato per le prove. La prima impostazione protegge i fotogrammi futuri: non si distribuisce al browser un archivio completo contenente già la soluzione o URL prevedibili del volto finale.

Il server prepara la sequenza prima di avviare il timer. La regia può filtrare i personaggi con foto per mazzo, ambito e categoria. Il server estrae un personaggio inedito. Alla ripresa, le viste recuperano il fotogramma e il tempo residuo. I criteri di selezione e i requisiti delle immagini sono descritti nella [guida al Morphing](MORPHING.md).

### 6.5 Lettura delle labbra

L’esecutore legge una frase sul telefono indicato, la memorizza e la articola senza voce. I compagni provano a indovinarla a voce. Chi esegue la prova segnala **Indovinato** e un caposquadra avversario verifica la frase. In **Solo regia** l’organizzatore registra le decisioni dopo la restituzione del telefono. Il successo concordato vale tre punti.

### 6.6 Scova la parola

Un breve indizio accompagna un’unica frase di 3–9 parole. La TV presenta le caselle, gli spazi e la punteggiatura. Il server distribuisce gli svelamenti lungo il tempo di gioco. Ogni passo scopre tutte le occorrenze di una stessa lettera. L’ultima lettera distinta resta nascosta fino alla chiusura. Alla prenotazione si congelano tabellone e tempo totale. Parte il tempo di risposta della squadra prenotata. Dopo un errore si applicano la penalità e l’eventuale esclusione. Lo svelamento delle lettere riparte automaticamente dopo l'avviso.

| Contenuto | Esecutore | Compagni | Avversari | TV |
| --- | --- | --- | --- | --- |
| Frase da articolare | Sì | Alla chiusura | Alla chiusura | Alla chiusura |
| Indizio e caselle di Scova la parola | Nessun esecutore | Sì | Sì | Sì |
| Soluzione di Scova la parola | Nessun esecutore | Alla chiusura | Alla chiusura | Alla chiusura |
| Risposta inviata in Lettura delle labbra | Se presente | Sì | Sì | Sì |
| Risposta errata in Scova la parola | No | No | No | No |

### 6.7 Verifica delle risposte

Il telefono ufficiale scrive la soluzione. In **Scova la parola** la risposta deve coincidere con l’intera frase, inclusi accenti e punteggiatura. Maiuscole, spazi superflui, composizione Unicode e apostrofi tipografici sono equivalenti.

Nelle altre prove a prenotazione il server confronta la risposta con la soluzione e le varianti ammesse. Si tollera una sola modifica in una parola della soluzione di almeno cinque lettere. In presenza di cifre il controllo è esatto. Per i titoli delle canzoni è ammessa l'aggiunta o l'omissione di un articolo italiano iniziale. Il nome dell'artista da solo non basta.

In **Lettura delle labbra**, **Mimo**, **Parole vietate** e **Disegno** la verifica avviene a voce secondo le regole della sezione 5.2.

### 6.8 Altri moduli

Per [Ghigliottina, Mimo, Indovina chi sono e Metti in ordine](NUOVE_PROVE.md) valgono le modalità descritte nella sezione 5. Per [Indovina la canzone](PROVA_MUSICALE.md) il server attende le conferme di Echo prima di far avanzare gli orologi. Per [Indovina cosa disegno](DISEGNI.md) la matita si ferma alla prenotazione e riparte dal tratto interrotto dopo un errore.

I riferimenti a Taboo e Pictionary descrivono la meccanica. Nome, grafica e cataloghi del prodotto dovranno essere originali o utilizzabili con autorizzazione. Le sequenze di volti e i relativi media mantengono provenienza e condizioni d'uso.

## 7. Esperienza visiva e uso dei dispositivi

**Direzione proposta:** sala giochi contemporanea, sfondo scuro, accenti vivaci, carte grandi, animazioni brevi, suoni riconoscibili e forte identità delle squadre. Una famiglia grafica comune collega tutti i minigiochi.

| Superficie | Priorità |
| --- | --- |
| Telefono personale non ufficiale | Contenuti consentiti dal profilo del gioco, ruolo e stato chiari; prenotazione non disponibile |
| Telefono esecutore | Carta segreta leggibile, protezione dal mostrare accidentalmente il contenuto |
| Telefono ufficiale / console squadra | Prenotazione grande, stato di abilitazione, risposta, proposte e consensi secondo permessi |
| Regia organizzatore | Avvio, ruoli, telefono ufficiale, profili di visibilità, consultazioni e dispositivi connessi |
| TV | Attività pubblica, timer, squadra di turno, prenotazione e classifica leggibili da lontano |
| Carte e archivi | Panoramica per gioco, generazione, revisione, gestione mazzi, importazione, esportazione e configurazione AI |

Accessibilità: simboli insieme ai colori, contrasto adeguato, opzione movimento ridotto, testo ridimensionabile, vibrazione/audio opzionali e navigazione senza touch dove necessaria. Interfaccia iniziale italiana; struttura pronta alla localizzazione.

La PWA deve segnalare chiaramente connessione persa, riconnessione, ruolo cambiato, telefono ufficiale e finestra saltata. I consensi mostrano chi ha risposto, la soglia applicata e lo stato del fermo. Le indicazioni sui contenuti offline incompleti appartengono alla futura modalità locale. Non deve mostrare una prenotazione come vincente prima della conferma del server.

### TV: APK per Android TV e Fire TV Stick

**Requisito aggiornato:** realizzare un client TV installabile. I primi target sono Android TV e Fire TV con **Fire OS**; la PWA sui telefoni rimane distinta dall'app TV.

| Superficie | Scelta proposta |
| --- | --- |
| Telefoni e regia | React + TypeScript, distribuzione web/PWA |
| Android TV | APK Android, contenitore Kotlin e vista TV React/TypeScript condivisibile |
| Fire TV con Fire OS | Variante APK verificata su dispositivo reale, senza dipendenze obbligatorie da Google Play Services |
| Fire TV con Vega OS | Eventuale porting e pacchetto dedicato; un APK Android non è un binario compatibile |

Il riuso di React tramite WebView è una **proposta da collaudare**, adatta alla prima vista con carte, immagini e classifica. Il contenitore nativo gestisce ciclo di vita, telecomando, audio e installazione. Se i requisiti multimediali o la compatibilità lo richiedono, la vista TV può essere nativa o adottare un runtime TV dedicato senza cambiare i contratti backend.

**Vincolo verificato:** Fire TV non identifica un solo sistema operativo. Amazon distingue i binari Fire OS da quelli Vega OS; prima di promettere un APK compatibile si registra modello e OS del dispositivo [S22]. Android TV richiede una UI utilizzabile con telecomando/D-pad, senza touchscreen [S21].

Funzioni richieste: launcher TV, focus visibile, tasto Indietro, associazione tramite codice breve approvato dalla regia autenticata, token limitato alla stanza, HTTPS/WSS, fullscreen, gestione sospensione/riapertura e riallineamento dei media. La chiusura o sospensione della TV non modifica da sola lo stato della partita sul server.

**Sicurezza proposta per il contenitore:** asset applicativi affidabili, sole origini consentite, comunicazioni remote cifrate, niente navigazione arbitraria o bridge JavaScript privilegiato esposto a pagine estranee; credenziali e segreti esclusi dai log. I media futuri del morphing mantengono le autorizzazioni server anche dentro l'APK.

Il primo banco di prova include almeno un Android TV e una Fire TV con OS identificato: installazione, pairing, telecomando, audio, immagini, riconnessione e ripresa della partita. Firma e aggiornamento dell'APK fanno parte della consegna. Pubblicazione negli store è una fase separata; per la prova personale è possibile pianificare l'installazione diretta del pacchetto firmato.

## 8. Architettura tecnica proposta

### 8.1 Scelte principali

| Area | Proposta | Motivazione |
| --- | --- | --- |
| Backend | C# su .NET 10 LTS e ASP.NET Core | Base supportata per API, autorizzazioni e servizi; politica verificata [S1] |
| Realtime | ASP.NET Core SignalR con client TypeScript | Comunicazione server/client e destinatari selezionati [S3] |
| Persistenza | PostgreSQL 18, EF Core e provider Npgsql compatibili | Relazioni, transazioni, dati di gioco e payload JSONB [S2] |
| Frontend | React + TypeScript, build Vite e PWA per telefoni/regia | Vista TV riutilizzabile in client APK, con collaudo dedicato |
| TV | APK Android/Fire OS, contenitore Kotlin proposto | Telecomando, lifecycle e pairing; eventuale Vega OS separato |
| Identità | Account MoscoGame e sessioni per partecipanti/dispositivi | Organizzatore autenticato, accessi limitati per stanza |
| Stato client | Query per dati server e store limitato alla UI | L'autorità del gioco resta nel backend |
| Disegno | Canvas con protocollo di tratti | Feedback locale rapido e riproduzione sugli altri schermi |
| Media | Object storage in cloud e contratto di storage portabile | Immagini e audio fuori dalle tabelle; archivio locale futuro |
| Attività AI | Worker .NET con coda persistita e adattatori | Generazione fuori dal percorso della prenotazione |
| Deploy iniziale | Container per applicazione, PostgreSQL e reverse proxy | Ambienti cloud riproducibili; distribuzione locale futura |
| Osservabilità | Log strutturati, metriche e tracing OpenTelemetry | Diagnosi dei problemi di partita e dei connettori |
| Contratti | API HTTP versionate, OpenAPI ed eventi realtime versionati | Integrazione frontend, dispositivi e compatibilità |

Le versioni patch e le dipendenze React/EF Core/Npgsql saranno fissate nel progetto software dopo una verifica congiunta di supporto e compatibilità. Nessuna dipendenza obbligatoria da uno specifico servizio cloud.

### 8.2 Monolite modulare come base

**Proposta:** un backend distribuibile con moduli interni e confini chiari. Una soluzione industriale richiede affidabilità e contratti verificabili; il primo rilascio non richiede un servizio indipendente per ogni gioco.

Moduli funzionali:

- Identità e accessi.
- Più stanze indipendenti, proprietari, squadre e partecipanti.
- Motore di partita, turni, timer e modificatori.
- Punteggi, proposte di esito e consensi tra squadre.
- Profili di visibilità versionati per gioco e fase.
- Archivi per gioco, mazzi, revisioni e pacchetti.
- Orchestrazione AI.
- Registro dei giochi e relativi adattatori.
- Display e dispositivi.
- Sospensione persistente, ripresa e portabilità; sincronizzazione offline futura.

Il dominio resta separato da HTTP, SignalR, PostgreSQL e provider AI. API e hub sono ingressi dello stesso livello applicativo: non duplicano le regole.

### 8.3 Relazioni fra i componenti

```mermaid
flowchart TD
    P["PWA telefoni e regia"] --> H["API e hub SignalR"]
    T["Vista TV"] --> H
    E["Pulsanti ESP32 futuri"] --> D["Adattatore dispositivi"]
    D --> M["Motore partita e moduli"]
    H --> M
    M --> DB["PostgreSQL"]
    M --> C["Archivi e media"]
    A["Worker AI"] --> C
    A --> L["Provider AI autorizzato"]
```

Il diagramma descrive una singola autorità, inizialmente online. Il futuro server locale riutilizzerà i contratti del dominio; la sua distribuzione non fa parte del primo rilascio. Il worker prepara contenuti; soltanto il motore può cambiare stato di gioco e punti.

## 9. Contratto dei moduli e modificatori futuri

Ogni modulo dichiara ID/versione, modalità ammesse, schema della carta, attori ed eventuale esecutore, capacità richieste, tempo totale, tempo di risposta, comportamento dei media e **profilo di visibilità per ruolo/fase**.

Il motore fornisce prenotazione, consultazioni e movimenti punti. Il modulo interpreta la prova e propone gli effetti previsti dal profilo; non può aggirare l'accordo richiesto o concedere a un telefono personale il permesso ufficiale.

| Responsabilità | Motore comune | Modulo |
| --- | --- | --- |
| Stanze, squadre e turnazione | Gestione autorevole | Usa i contratti |
| Telefono ufficiale e prenotazione | Autorizzazione e assegnazione atomica | Dichiara l'uso della prenotazione |
| Visibilità | Applica profilo versionato | Dichiara contenuti, ruoli e fasi |
| Timer | Congela/riprende gli orologi previsti | Configura tempi per tipo di gioco |
| Media progressivi | Stato e indice autorevoli | Definisce sequenza e passo |
| Esito | Verdetto automatico o accordo tra squadre secondo il gioco | Definisce regole di confronto e punteggi |
| Pausa | Fermo immediato e maggioranza stretta | Dichiara elementi temporali da sospendere |
| Annullamento | Consenso unanime e compensazioni | Definisce gli effetti e i contenuti coinvolti |
| Ripresa | Automatica dopo un errore, unanime dopo una pausa approvata | Per la musica attende la conferma di Echo |
| Esclusione temporanea | Conta le finestre saltate e garantisce almeno una squadra ammessa | Applica le impostazioni del gioco |
| Rendering | Shell e componenti condivisi | Viste React specifiche |

**Modularità iniziale:** moduli fidati registrati nella build. Aggiungere un gioco può richiedere aggiornare backend e frontend; il profilo di visibilità e i parametri esposti sono invece modificabili per configurazione.

La partita salva versioni di modulo, carta, regole e visibilità. Le modifiche da prove sul campo non cambiano retroattivamente segreti o punteggi di un'attività avviata.

**Estensioni future:** modificatori prima della selezione, prima dell'avvio, dopo l'esito e prima del cambio turno. Effetti ordinati, versionati e controllati; prevenzione di bonus doppi, cicli e combinazioni incompatibili. L'AI può proporre soltanto azioni autorizzate.

## 10. Realtime, concorrenza e ripristino

**Risposta alla domanda tecnologica:** .NET e React sono adeguati per questo genere di tempo reale aggiungendo SignalR. SignalR supporta WebSocket e trasporti alternativi; non sostituisce il motore di stato e le verifiche dei comandi [S3].

### 10.1 Una sola autorità per partita

- Il server decide ordine delle azioni, stato, timer e prenotazione; conferma gli esiti solo dopo i consensi richiesti.
- Ogni comando porta identificativo univoco, partita, attività e versione attesa quando serve.
- L'attore è ricavato dalla sessione autenticata; squadra, ruolo e qualifica di telefono ufficiale sono verificati sul server.
- I cambiamenti di stato sono serializzati per partita e confermati in transazione; partite indipendenti non condividono un blocco globale.
- Ogni query, canale e lavoro AI porta il contesto della partita e verifica l'accesso; conoscere un ID non autorizza a usarlo.
- I limiti di stanze, connessioni e generazioni sono configurabili per organizzatore e per installazione.
- Una prenotazione usa una condizione atomica sullo stato; l'assegnazione non dipende da due controlli separati.
- Un vincolo persistente e una chiave di idempotenza impediscono doppi tentativi, doppi voti della stessa squadra o doppi punti.
- Proposte e consultazioni hanno un ID/versione; un consenso tardivo per una richiesta già conclusa viene respinto.
- Prenotazione, pausa e scadenza concorrenti sono ordinate sulla stessa autorità: una pausa successiva non rende valido un comando già scaduto.
- Stato, movimenti punti ed eventi da pubblicare vengono salvati insieme, con outbox transazionale.
- La consegna può ripetersi: client e consumatori deduplicano gli eventi tramite ID/versione.

Una coda in memoria può ordinare le richieste nel singolo processo; la correttezza non dipende soltanto da quella coda. Una seconda istanza richiederà proprietà esclusiva della stanza, lease/fencing o partizionamento verificabile. Un backplane SignalR distribuisce messaggi ma non risolve la concorrenza di gioco.

### 10.2 Timer e riconnessione

Il server mantiene separati tempo totale della prova, tempo di risposta e progresso dei media. Trasmette stato, ora di riferimento, scadenze, tempi congelati, indice del morphing e stato dei consensi. Il client disegna i contatori con un orologio monotono ricalibrato; gli scatti del morphing sono eventi della timeline, non l'orologio autorevole del gioco.

Nel Morphing la prenotazione congela tempo totale e immagini e attiva il solo timer di risposta. Un errore mantiene il fermo per 1,5 secondi prima della riapertura automatica. Una pausa respinta riprende dal valore memorizzato senza consumare il periodo di voto o generare un nuovo salto di finestra.

Alla riconnessione, il server rivalida appartenenza e ruolo e invia una nuova vista autorizzata con versione corrente. Non si presume che i messaggi persi siano stati consegnati. I gruppi SignalR sono strumenti di instradamento, non un confine di autorizzazione [S4].

Un telefono sospeso dal sistema operativo non può garantire una connessione continua. Al rientro la UI recupera lo stato; per il gioco attivo si raccomanda lo schermo in primo piano, con blocco spegnimento dove supportato e un comportamento di fallback.

**Proposta di ripristino:** dopo riavvio del server una prova incompleta torna in un fermo tecnico che conserva punti, tempi, fotogramma, telefono ufficiale e consultazioni persistite. Il fermo tecnico è distinto dalla pausa chiesta da una squadra e non assegna penalità. La procedura di ripartenza deve rispettare i consensi del gioco, in particolare i Riprendi unanimi delle prove pubbliche progressive.

La perdita di una connessione non riduce automaticamente il numero di squadre necessario per un consenso. La gestione delle assenze prolungate resta da decidere.

## 11. Offline: predisposizione architetturale per una fase futura

### 11.1 Ambito confermato

**Confermato:** per ora la partita offline è **soltanto una predisposizione**. Il primo rilascio giocabile richiede la connessione all'autorità online. Non include installatore di server locale, sincronizzazione, pacchetti offline completi o collaudo di una serata senza Internet.

Un backend avviato sul PC durante lo sviluppo o un connettore AI personale locale non costituiscono una consegna di multiplayer offline.

### 11.2 Cosa predisporre ora

- Dominio indipendente da uno specifico servizio cloud.
- Contratti portabili per storage, identità di stanza e provider di contenuti.
- Stato, orologi e consensi persistibili con una sola autorità.
- Identificativi e versioni adatti alla futura esportazione di partite e contenuti.
- Media con manifest e riferimenti gestibili anche da storage locale.
- Frontend PWA con gestione chiara della disconnessione, senza simulare una partita autonoma.
- Configurazione e dipendenze che consentano un successivo pacchetto locale.

Questi confini fanno parte della fondazione; implementazione e verifica del trasporto/salvataggio offline verranno pianificate separatamente.

### 11.3 Ipotesi di evoluzione, da validare quando richiesta

| Modalità futura | Autorità possibile | Requisiti da verificare |
| --- | --- | --- |
| Locale con Internet | Server .NET/PostgreSQL sul PC o mini PC | LAN, accesso dai dispositivi, contenuti e connettori autorizzati |
| Locale senza Internet | Stesso server con contenuti predisposti | Media completi, autenticazione locale, risorse prive di dipendenze esterne |
| Pratica su singolo dispositivo | Runtime dedicato o modulo separato | Scopo e regole ancora da definire |

Per il multiplayer locale si considera un server sul PC dell'organizzatore, distinto dai browser dei telefoni. Shell PWA in cache e partita multiplayer operativa sono capacità diverse.

Service worker e installabilità richiedono HTTPS oppure localhost del dispositivo [S5]. Il futuro pacchetto locale dovrà risolvere nomi, certificati attendibili e accessibilità LAN su telefoni e TV reali. Queste prove non bloccano ora il primo rilascio online.

### 11.4 Disconnessione nel rilascio iniziale

Un dispositivo che perde il canale online mostra l'attesa e si riallinea alla riconnessione. Non accoda prenotazioni/risposte competitive da riprodurre in seguito. Se manca l'autorità di gioco, la partita non prosegue autonomamente sui client.

La futura sincronizzazione dovrà preservare una sola storia della partita, deduplicare importazioni e impedire due autorità contemporanee. Migrazione cloud-locale durante una prova e fusione di partite divergenti non sono capacità iniziali.

## 12. Carte e archivi per gioco

In **Regia → Carte e archivi** (`/archivi`) l’organizzatore consulta la disponibilità per gioco, prepara lotti e importa materiale proprio. **Generazione**, **Revisione** e **Gestione mazzi** mostrano direttamente le soluzioni. La **Coda di generazione** raccoglie i lavori in corso e la cronologia. I contenuti condivisi devono essere approvati prima che altri organizzatori possano usarli.

Gli archivi di una nuova installazione partono vuoti. La [migrazione](ESERCIZIO.md#aggiornare-gli-archivi) rimuove la vecchia tabella delle carte iniziali e riunisce in una vista i dati già presenti, conservando contenuti personali e approvazioni.

La regia sceglie la fonte in modalità manuale e per ciascun gioco del tabellone. La [tabella delle fonti](../README.md#carte-e-archivi) elenca tutte le prove.

- Con **Mazzo**, il server usa una carta giocabile della selezione. Se non si restringono i mazzi, considera tutte le raccolte accessibili della fonte scelta. Le prove visive richiedono materiale già disponibile. Parole vietate richiede un mazzo pronto per i cambi di carta durante il turno.
- Con **AI dinamica · ChatGPT**, le prove testuali compatibili ricevono una carta generata e verificata per il turno. Nella prova musicale l'AI può proporre titolo e artista per Echo.
- Per le schede musicali la regia sceglie esplicitamente tra ascolto e indizi. Per l’ascolto serve il telecomando Echo.

### 12.1 Modello della carta

Campi comuni proposti: ID e versione, modulo/schema, lingua, tema, difficoltà editoriale, fascia di pubblico, titolo interno, payload specifico, risposte accettate, classificazione dei segreti, media, provenienza, licenza, stato di revisione, impronta antiripetizione e data di validità quando rilevante.

**Campi AI aggiuntivi:** provider/modello, versione prompt, configurazione di generazione, verifiche eseguite, rapporti di revisione, eventuali fonti, revisore umano e consumi registrati quando disponibili. Le chiavi e i token non fanno parte della carta.

Il database mantiene separati i contenuti pubblici dalle viste di risposta. Un payload JSONB specifico del modulo resta soggetto a schema e versione; non è un contenitore privo di controlli.

### 12.2 Ciclo di vita e pacchetti

Stati proposti: bozza, generata, verificata automaticamente, in revisione, approvata, respinta, in quarantena, ritirata. Le carte approvate sono disponibili per partite affidabili; modificare una carta crea una nuova revisione.

Il formato di scambio per le carte testuali è JSON. L'interfaccia consente una carta o un elenco dello stesso gioco. La verifica server precede l'importazione dell'intero gruppo. Il file esportato contiene anche le soluzioni e va custodito dalla regia.

Il server verifica che i soggetti siano inediti nella partita. Se le carte non bastano per il calendario, la regia può modificare i filtri, ridurre i turni o aggiungere materiale prima di avviare il tabellone.

### 12.3 Generazione e approvazione

Ogni organizzatore dispone di una [coda persistente](../README.md#coda-di-generazione) per tutti i giochi. Ogni lotto richiede da 1 a 1.000 carte, con 100 come valore iniziale. Il pubblico di riferimento è in Italia. Si sceglie un livello fisso oppure una ripartizione modificabile tra facile, media e difficile, inizialmente 40%, 45% e 15%. Il [connettore aggiornato](../tools/plus/README.md#pianificazione-dei-lotti) pianifica i soggetti per livello. Il revisore valuta la difficoltà rispetto al pubblico senza conoscere il livello richiesto.

Ogni carta parte in bozza ed è subito esaminabile. La regia può usare [Approva tutte](../README.md#approvazione-rapida) per le carte idonee già generate, anche nei lotti attivi. A coda conclusa la regia sceglie [approvazione manuale, automatica o selettiva](../README.md#approvazione-a-fine-coda) sull’intera coda o su un lotto. I vincoli di validità e i diritti sulle foto restano obbligatori. La scelta riguarda solo i risultati presentati.

Le [statistiche aggregate](ESERCIZIO.md#statistiche-delle-carte) descrivono gli esiti nelle partite reali. La [pulizia globale dei contenuti](RESET-CONTENUTI.md) è facoltativa e separata dall’aggiornamento.

## 13. Accesso personale e generazione dinamica

### 13.1 Piano ChatGPT e credenziali

La generazione usa il piano ChatGPT personale autorizzato dall'organizzatore. Non è previsto un provider a consumo. L'accesso a un piano rimane soggetto alle autorizzazioni e alla disponibilità dell'account.

La password del proprio account non è un'API. MoscoGame propone il pulsante ufficiale di collegamento; l'utente si autentica presso OpenAI e concede separatamente i permessi per usare il piano. L'app custodisce i token autorizzati, non username/password OpenAI [S6][S7].

**Verifica al 13 dicembre 2026:** Plus non include la normale fatturazione API, ma gli utenti idonei possono autorizzare strumenti partecipanti a usare la disponibilità del piano tramite Sign in with ChatGPT [S10]. Idoneità di MoscoGame, modalità locale/remota, account, capacità e quote devono essere provate prima di promettere questa funzione.

| Percorso disponibile | Gestione della sessione | Requisito per la partita |
| --- | --- | --- |
| Servizio personale sul server | Profilo dell'organizzatore conservato dal servizio AI | Servizio disponibile e autorizzazione valida |
| Connettore sul PC | Token in memoria sul computer dell'organizzatore | Computer acceso con il connettore attivo |

**Prova iniziale obbligatoria di fattibilità:** login ufficiale, controllo dei permessi, richiesta realmente completata, rinnovo/revoca e gestione delle quote nel tipo di installazione previsto. Un login riuscito non prova da solo il permesso di inferenza.

L'uso remoto/commerciale non viene dedotto dal solo fatto che il repository sia pubblico. Se l'integrazione disponibile richiede un runtime personale locale, si valuta generazione/importazione delle carte senza trasformarlo in un servizio pubblico che redistribuisce l'account. Il collegamento live al cloud richiede un percorso esplicitamente ammesso.

### 13.2 Provider, risorse e separazione delle partite

Il connettore distingue le richieste di testo, le schede specializzate, la verifica visiva dei disegni e la scelta musicale. Morphing usa immagini già preparate.

Le connessioni AI hanno un titolare. I lavori portano partita, richiedente e connessione autorizzata; un giocatore o un dispositivo non può consumare liberamente la disponibilità personale dell'organizzatore.

Il piano è condiviso fra le partite dello stesso organizzatore. Le richieste di partita hanno precedenza sui lotti alla fine della chiamata in corso. Il tabellone può preparare una sola prova futura per stanza, riservata al turno previsto.

Le credenziali restano sul backend o nel runtime personale autorizzato, protette a riposo e revocabili; sono escluse da React, TV, ESP32, URL e log. Si applicano timeout e ritentativi limitati. Eventuali nuovi provider o percorsi di addebito richiedono configurazione esplicita.

Il connettore personale locale è distinto dall'offline multiplayer, che resta soltanto predisposto.

### 13.3 Livelli di impiego dell'AI

| Livello | Funzione | Prima collocazione |
| --- | --- | --- |
| A — Preparazione | Generare mazzi per tema, lingua, pubblico e difficoltà | Primo uso, con revisione |
| B — Generazione diretta | Preparare la prossima carta durante la partita | Scelta per gioco con istruzioni della regia |
| C — Adattamento | Proporre difficoltà o argomenti in base agli esiti | Sperimentazione misurata |
| D — Azioni dinamiche | Suggerire varianti/eventi fra azioni consentite | Fase successiva con conferma regia |

La regia imposta il profilo della partita e può precisare tema, difficoltà e istruzioni per gioco. Con **Guida le prossime prove AI** aggiorna le richieste future della sola partita interessata. Una carta già in gioco rimane invariata.

Nelle prove di squadra il timer parte al termine del conto alla rovescia avviato dall’esecutore. Nelle altre prove parte quando la prova è disponibile. In caso di timeout, quota esaurita o carta respinta, il turno manuale non parte. Il tabellone conserva prova e squadra e consente di riprovare. Nessun errore avvia la pesca da un altro mazzo o anticipa una prova successiva.

**Adattamento equo:** difficoltà inizialmente scelta dall'organizzatore. Successivamente si possono usare frequenza di successo, tempo di risposta e giudizi sulle carte; un suggerimento AI resta entro limiti fissati, viene registrato e si applica preferibilmente fra giri completi. Non si altera in segreto il vantaggio di una squadra.

**Azioni dinamiche:** l'AI propone un tipo di azione e parametri validati. Il motore controlla prerequisiti, limiti e compatibilità; solo dopo l'eventuale conferma applica l'effetto. Nessuna esecuzione di codice prodotto dal modello e nessuna riscrittura libera delle regole.

## 14. Verifica della qualità delle carte AI

La qualità è un requisito centrale. Una seconda risposta dello stesso modello non è una prova di correttezza: può ripetere lo stesso errore. Il processo combina controlli deterministici, riscontri e revisione umana.

### 14.1 Procedura proposta

1. **Generazione strutturata:** contenuto secondo lo schema del modulo e i parametri richiesti.
2. **Validazione formale:** campi obbligatori, limiti, lingua, file/media esistenti e compatibilità.
3. **Controlli specifici:** duplicati, parola obiettivo fra quelle vietate, forme linguistiche, risposta mancante, ambiguità rilevabili e segreti nei campi pubblici.
4. **Revisione critica separata:** nuova richiesta con rubrica di valutazione e rapporto dei difetti; opzionalmente modello/provider diverso per ridurre errori correlati.
5. **Verifica fattuale per i quiz:** riscontro della soluzione su fonti affidabili dove necessario. Un URL inventato dal modello non conta come fonte verificata.
6. La regia sceglie come approvare le bozze e controlla individualmente i ritratti e i relativi diritti. Chi ha visto le risposte dovrebbe evitare di usarle a proprio vantaggio in partita.
7. **Monitoraggio in partita:** segnalazione della carta, proposta di annullamento da un'avversaria e accettazione unanime quando necessaria; quarantena prima del riuso.
8. **Valutazione periodica:** confronto con un insieme di carte controllate e casi difettosi, prima di cambiare modello o prompt.

### 14.2 Rubrica per gioco

| Modulo | Difetti da cercare |
| --- | --- |
| Parole vietate | Parola segreta ripetuta, vietate duplicate o inutili, difficoltà incoerente, soggetto incomprensibile |
| Disegno | Soggetto difficilmente rappresentabile, più interpretazioni incompatibili, istruzioni che rivelano la soluzione |
| Domande | Falso fattuale, domanda ambigua, risposta non univoca, nozione scaduta, varianti legittime non accettate |
| Morphing | Media errato/mancante, soluzione riconoscibile solo per errore, risposta nel nome file, trasformazione inutilizzabile, provenienza mancante |

La verifica automatica può lasciare errori. In archivio la regia può controllare le bozze prima dell’approvazione. Durante la partita la carta generata resta riservata fino al momento previsto dalle regole di visibilità.

L'organizzatore che partecipa può utilizzare mazzi preparati da altri oppure scegliere la generazione dinamica per le prove compatibili. La revisione editoriale del mazzo e la valutazione della risposta in partita sono processi distinti.

Obiettivo di valutazione iniziale proposto: campione umano di almeno 50 carte per ciascun modulo testuale, più un insieme di errori intenzionali. Si misurano validità dello schema, errori fattuali/ambiguità, adeguatezza della difficoltà, duplicazioni, costo e tempo di generazione. I casi gravi noti devono essere respinti; non si promette assenza assoluta di errori su contenuti nuovi.

Le richieste AI trattano temi e materiale importato come dati, con strumenti e accessi limitati. Il modello non riceve credenziali né un accesso libero al database della partita.

## 15. Modello dati concettuale

| Entità | Scopo e vincoli principali |
| --- | --- |
| User / ExternalIdentity | Account interno e identità esterne; collegamento con identificatore verificato |
| GameSession | Proprietario autenticato, stanza, autorità, stato, configurazione e versione |
| SessionCheckpoint / SuspensionRecord | Checkpoint durabile, causa di sospensione, tempi congelati e autore della ripresa |
| Team / TeamMembership | Profilo squadra e appartenenza nella sessione |
| Participant / SessionRole | Identità ospite o utente, ruolo e permessi correnti |
| GameDefinition / GameModuleVersion | Modulo, capacità e versione compatibile |
| RulesetVersion | Punteggi, limiti, selezione e modificatori congelati per partita |
| VisibilityProfileVersion | Matrice per modulo, contenuto, ruolo e fase; versione usata dall'attività |
| GameTimingProfile | Tempo totale, risposta e progresso per tipo di gioco |
| Turn / Activity | Squadra di turno, modulo, carta, ruoli, orologi separati e stato |
| ActivityMediaState | Indice del fotogramma e frazione residua del passo congelato |
| Card / CardRevision | Identità della carta, payload immutabile e ciclo di revisione |
| ContentPack / MediaAsset | Pacchetti, integrità, file, provenienza e disponibilità |
| BuzzWindow / BuzzAttempt / AnswerAttempt | Finestra numerata, ammissione, richiesta ufficiale, risposta e idempotenza |
| WindowEligibility | Eventuale esclusione dalla sola finestra successiva e rientro |
| OutcomeProposal / OutcomeAcceptance | Proposta e accordo limitati alle prove di squadra che li richiedono |
| Consultation / TeamVote | Pausa o annullamento, soglia, squadre richieste e voto univoco |
| ResumeAcknowledgement | Riprendi di ogni squadra dopo una pausa approvata |
| ScoreEntry | Movimento punti firmato dal comando applicativo e motivo |
| Device / DeviceAssignment | Telefono ufficiale, altri telefoni, display o pulsante futuro; capacità e trasferimenti |
| AiConnection / GenerationJob | Riferimento protetto al provider e lavoro di generazione |
| ValidationReport / ContentFeedback | Controlli, difetti, revisione e segnalazioni |
| OutboxEvent / AuditEntry | Pubblicazione affidabile e operazioni rilevanti |
| ImportReceipt, futura | Deduplicazione delle importazioni nella futura modalità portabile |

Relazioni e vincoli fanno riferimento alla partita: appartenere alla squadra X in una stanza non autorizza accesso a un'altra. Timestamp di persistenza in UTC e formattazione locale nell'interfaccia. UUID o identificativi equivalenti per importazione senza collisioni.

PostgreSQL conserva dati transazionali e metadati. File multimediali restano nello storage, con riferimenti opachi e controlli di accesso. La cronologia dei punti e l'audit non implicano un'architettura event sourcing completa.

## 16. Modulo ESP32: progettazione iniziale

**Requisito aggiornato:** progettare da subito un modulo con **ESP32, un pulsante e un buzzer**, a batteria ricaricabile. L'utente dispone di più modelli con Wi-Fi/Bluetooth: si usa per ora un target logico generico; pin, scheda, alimentazione e compilazione specifica verranno specializzati successivamente.

**Vincolo confermato:** firmware con **Espressif ESP-IDF**, senza framework Arduino. Il progetto fisico definitivo e la realizzazione del contenitore 3D seguono il prototipo misurato.

### 16.1 Funzioni del pulsante

Il server invia la modalità, la partita, la squadra e la finestra corrente. Il dispositivo interpreta il singolo pulsante secondo la prova; non decide autonomamente punti, consenso o scadenze.

| Modalità | Pressione | Feedback |
| --- | --- | --- |
| Risposta | Evento di risposta/prontezza della squadra, secondo il modulo | Ricezione e stato confermati dal sistema |
| Buzz / prenotazione | Richiesta di assegnazione della risposta nella finestra aperta | Suono diverso per richiesta inviata, prenotazione vinta o rifiutata |
| Timer | Richiesta di azione temporale ammessa dal gioco | Avvio/fermo/scadenza confermati; la pausa rispetta i consensi |
| Non armato / disconnesso | Nessuna azione competitiva valida | Segnale sonoro di stato, senza simulare una prenotazione riuscita |

Le modalità Risposta e Buzz non determinano da sole se debba rispondere una sola squadra o tutte: lo decide il modulo. La mappa dei gesti e il significato esatto di “funzione timer” restano da validare. Non si introduce una nuova regola di risposta simultanea senza definirla.

Il buzzer fisico può emettere feedback e segnalazioni della prova; la scelta di buzzer attivo o passivo dipende dall'hardware. LED e display sono espansioni successive, non componenti necessari al primo modulo.

### 16.2 Blocchi hardware generici

| Blocco | Predisposizione |
| --- | --- |
| ESP32 | Scheda con radio compatibile; configurazioni per target separate |
| Pulsante | Ingresso GPIO con pull-up/pull-down e debounce coerente tra dispositivi |
| Buzzer | Uscita tramite circuito di pilotaggio dimensionato per il componente |
| Alimentazione | Batteria, protezione, ricarica, regolazione e interruttore da scegliere sul target reale |
| Programmazione | Collegamento di debug/flash accessibile nel prototipo |
| Contenitore | Supporto e accessibilità di pulsante e ricarica; modello 3D dopo le misure |

Non vengono fissati pin o collegamenti elettrici universali tra schede diverse. Tipo di batteria, tensioni, corrente del buzzer, ingombri e protezioni servono prima dello schema definitivo.

### 16.3 Struttura firmware ESP-IDF

**Proposta:** componenti C/C++ su ESP-IDF con task/queue FreeRTOS, configurazione Kconfig e build riproducibili per target. ESP-IDF è il framework ufficiale Espressif [S12].

Componenti: acquisizione pulsante, orologio monotono, trasporto radio, protocollo, macchina a stati, feedback sonoro, provisioning, conservazione protetta delle credenziali e diagnostica.

L'evento di pressione viene registrato vicino all'acquisizione GPIO e passato a una coda; niente rete o suoni bloccanti nella routine di interrupt. Il debounce deve evitare duplicati senza introdurre differenze arbitrarie fra squadre. ESP-IDF offre un timer leggibile anche nei contesti previsti per misure fini; risoluzione del contatore e precisione della prenotazione sono grandezze diverse [S14].

Stati proposti: Da associare, Connesso, Armato, Richiesta inviata, Prenotazione assegnata, Temporaneamente escluso, Pausa, Disconnesso. Solo un'assegnazione autorevole produce il suono di vittoria.

### 16.4 Trasporto: confronto prima della scelta

| Opzione | Percorso | Valutazione progettuale |
| --- | --- | --- |
| Wi-Fi diretto | Pulsante → WSS → server online | Primo riferimento semplice; Internet entra nella variabilità temporale |
| Bluetooth LE | Pulsante → gateway → HTTPS/WSS → server | Richiede gateway e gestione sicura dell'associazione; supporto del target da verificare |
| ESP-NOW | Pulsanti → coordinatore ESP32/gateway → HTTPS/WSS → server | Candidato per raccogliere localmente le pressioni e usare un punto comune |
| Scambio distribuito tra pulsanti | Nodi che si comunicano gli eventi | Da studiare; non scelto come prima autorità perché può produrre vincitori discordanti |

**Raccomandazione progettuale:** confrontare il Wi-Fi diretto con un **coordinatore locale unico**, eventualmente tramite ESP-NOW. La prossimità fra pulsanti rende sensato il banco locale ma non elimina interferenze, perdita di pacchetti o ritardi.

ESP-NOW è documentato da Espressif per comunicazioni tra dispositivi e richiede comunque controlli applicativi di ricezione e duplicazione [S13]. Non è HTTPS: la tratta radio usa protezione e associazione proprie; il gateway usa HTTPS/WSS verso MoscoGame. Per BLE valgono analogamente autenticazione e cifratura del collegamento, non una presunta sessione HTTPS radio.

Il coordinatore per le prenotazioni è una periferica del gioco online. Non implica la realizzazione anticipata dell'intero multiplayer offline.

### 16.5 Un'unica decisione e una precisione misurata

Nessuna delle radio proposte garantisce da sola tempi deterministici. Si distinguono istante fisico di pressione, timestamp del dispositivo, arrivo al coordinatore e conferma del server.

Per il primo prototipo diretto vale l'ordine osservato dall'autorità server. Nel prototipo con coordinatore, **proposta**: il server delega esplicitamente una finestra a quel coordinatore, con identificatore, scadenza e capacità revocabile. I pulsanti della finestra passano tutti dallo stesso arbitratore tecnico, che decide una sola assegnazione e la riferisce al server.

La delega riguarda solo l'ordine delle prenotazioni, non il giudizio delle squadre sull'esito. Non devono coesistere, nella stessa finestra, un ordine cloud indipendente e un ordine locale concorrente. Il canale del telefono ufficiale viene sostituito o instradato secondo un profilo esplicito, non lasciato in gara con un percorso non comparabile.

Timestamp provenienti da nodi diversi richiedono sincronizzazione e una stima dell'incertezza. Il primo banco può usare un singolo orologio di ricezione sul coordinatore; anche questo include la variabilità radio e non prova l'ordine fisico assoluto. Una variante con timestamp locali deve prevedere drift, reset, integrità e controlli anti-manomissione.

Il collaudo registra latenza p50/p95/p99, dispersione, differenze per dispositivo, riordini, ritrasmissioni e pressioni quasi simultanee. Per la simultaneità si usa un segnale di riferimento comune e, quando disponibile, un analizzatore logico. Soglia di indistinguibilità e regola di spareggio si scelgono sui risultati; nessuna promessa anticipata al millisecondo.

### 16.6 Protocollo e sicurezza

**Versione di prova.** Registrazione una tantum per organizzatore, credenziale revocabile e assegnazione a una sola squadra in una sola partita. Una nuova assegnazione cambia la finestra valida anche se due partite sono allo stesso turno. La sospensione mantiene il legame, la chiusura lo libera. La regia può scollegare la scheda e ripristinare il telefono ufficiale. Il firmware attuale interroga il server via HTTPS. [Procedura per il pulsante](../firmware/README.md).

Messaggi proposti: associazione, stato/modalità, apertura finestra, pressione, ricevuta, assegnazione, blocco, pausa/ripresa, scadenza e diagnostica. Un evento porta almeno versione del protocollo, dispositivo, partita, finestra, sessione di avvio, contatore e ID univoco. Il timestamp da solo non autorizza una pressione.

Pairing approvato dall'organizzatore autenticato, identità per dispositivo, permessi limitati alla squadra e revoca. Contatori/sessioni proteggono da replay; ACK e ritentativi limitati non generano doppie prenotazioni. Una pressione vecchia non viene conservata offline per vincere una finestra successiva.

WSS verifica certificato e server; le alternative radio richiedono pairing e protezione adeguati. Il dispositivo non riceve password OpenAI né chiavi amministrative del backend. Per il prodotto si valuteranno storage protetto, firmware firmato e aggiornamenti verificati in base al chip selezionato [S15]. Provisioning definitivo e attivazione delle protezioni hardware verranno provati sul target specifico.

### 16.7 Consegne e prove

1. Contratti e progetto ESP-IDF generico, con adattatori di scheda.
2. Prototipo minimo pulsante/buzzer e simulatore del protocollo.
3. Due moduli reali sul banco: pressioni simultanee, connessione, duplicati e timer.
4. Confronto Wi-Fi diretto e gateway, con misure ripetibili.
5. Scelta del trasporto e del profilo che sostituisce la prenotazione da telefono.
6. Specializzazione per scheda, circuito batteria/buzzer e compilazione.
7. Misura consumo/autonomia, contenitore 3D e test di uso prolungato.

La progettazione è inclusa ora. Firmware, schema definitivo, flashing e prove fisiche richiedono la successiva fase di implementazione e la selezione del target; nessun test hardware è già dichiarato eseguito.

## 17. Sicurezza, autenticazione e affidabilità

**Requisito confermato:** protezione delle identità, delle partite e dei dispositivi, comunicazioni cifrate e verifiche di sicurezza. “A prova di sicurezza” viene tradotto in requisiti verificabili: nessun software può essere dichiarato immune da qualunque attacco.

### 17.1 Identità, trasporto e autorizzazione

- Account autenticato obbligatorio per creare, avviare, sospendere e riprendere una partita.
- Identità autenticata di partecipante oppure dispositivo per qualunque azione operativa. Gli ospiti ottengono una sessione limitata e revocabile.
- HTTPS per frontend/API/media protetti, WSS per realtime e dispositivi IP; nessun invio di credenziali in chiaro e nessuna modalità che disabiliti la verifica dei certificati.
- Policy TLS aggiornate e HSTS in produzione; verifica del trasporto anche tra proxy e servizi secondo il deployment.
- Database e storage non pubblicamente esposti; accesso di servizio con privilegi minimi e TLS verificato sulle tratte di rete.
- Cookie Secure/HttpOnly/SameSite, gestione CSRF, origini WebSocket consentite, scadenza e revoca delle sessioni.
- Verifica di partita, proprietario, ruolo, telefono ufficiale e fase a ogni comando, non soltanto all'apertura della connessione.
- Collegamento OpenAI tramite flusso ufficiale e consensi; password OpenAI mai nel database MoscoGame.
- Credenziali applicative gestite da un componente consolidato, limitazione tentativi, recupero sicuro e MFA per ruoli privilegiati come proposta iniziale.

I collegamenti BLE/ESP-NOW non sono HTTPS: richiedono autenticazione/cifratura radio e protezione dei messaggi appropriate. Il gateway espone solo le capacità assegnate e comunica con il backend su canale protetto.

### 17.2 Isolamento fra N partite e protezione dei contenuti

Un ID di partita o squadra non è un'autorizzazione. Query, hub, storage dei media, proposte, voti, lavori AI e comandi di dispositivo verificano sempre il contesto autorizzato.

Profili di visibilità versionati, anteprima per ruolo/fase, dati segreti esclusi dalle cache generiche, pulizia al cambio identità e nessun fotogramma futuro del morphing inviato in anticipo. TV e telefoni personali non possono accedere alla console amministrativa tramite chiamate dirette.

Limiti su connessioni, messaggi, payload, caricamenti e generazioni per impedire che una stanza esaurisca le risorse delle altre. Upload e importazioni verificano tipo, dimensione e percorsi; richieste verso provider/media esterni sono limitate alle destinazioni autorizzate.

Per i consensi: un voto per squadra, versione della proposta e nessun quorum ridotto automaticamente dalla disconnessione. Riutilizzare un messaggio non duplica punti, penalità o assegnazioni.

### 17.3 Verifiche richieste: DAST, codice e penetration test

Il riferimento a “dust test” viene interpretato progettualmente come **DAST**, test dinamici dell'applicazione, insieme a verifiche del codice e penetration test. Il piano segue un insieme applicabile e tracciato di requisiti OWASP ASVS, proposto a livello 2 [S16].

| Verifica | Cosa deve provare |
| --- | --- |
| Analisi del codice e dipendenze | Errori rilevabili staticamente, librerie vulnerabili e segreti accidentali |
| Test negativi di autorizzazione | Utente non autenticato, ruolo errato, stanza altrui, console revocata e token scaduto respinti |
| DAST autenticato | Percorsi raggiungibili dai vari ruoli e API; risultati conservati e riprovati dopo le correzioni |
| Realtime / WebSocket | Origini, handshake, revoche, autorizzazione dei singoli messaggi e limiti di volume |
| Abusi di gioco | Replay, due prenotazioni, voti ripetuti, alterazione punteggio e finestra chiusa |
| Ripristino | Arresto tra commit e risposta, ripresa doppia e sospensione con consenso incompleto |
| IoT e APK | Pairing, perdita/trasferimento dispositivo, certificati, storage e superfici native |
| Penetration test | Controllo manuale e indipendente sui rischi che gli scanner non coprono |

ZAP può eseguire scansioni attive e autenticate; vanno effettuate su un ambiente di collaudo autorizzato con dati di prova [S17]. La copertura realtime richiede prove specifiche e non viene dedotta da un report HTTP verde [S18].

**Proposta di gate di rilascio:** nessuna vulnerabilità critica o alta nota aperta nel perimetro concordato; ogni eccezione ha motivazione, titolare e scadenza. Report, limiti della verifica e difetti residui sono espliciti. Un penetration test indipendente è una consegna da pianificare prima della pubblicazione, non un risultato già ottenuto.

### 17.4 Affidabilità, sospensione e operatività

Migrazioni versionate, backup di database/media/chiavi necessari e prova di ripristino. Checkpoint di partita, movimenti punti e outbox persistenti; le informazioni confermate non risiedono soltanto nella memoria del processo.

Sospensione/ripresa idempotenti e autorizzate, lease/proprietà esclusiva quando si usano più istanze, recupero in fermo tecnico se l'arresto è inatteso. Un riavvio non consuma il timer congelato o assegna penalità retroattive.

Deploy tra partite, compatibilità dei moduli, aggiornamenti controllati di PWA/APK/firmware, health check, metriche e tracing. Log senza token, password o soluzioni riservate. Configurazioni di sviluppo/collaudo/produzione separate; nessuna chiave nel repository.

Il rilascio pubblico richiederà inoltre scelte esplicite su conservazione e cancellazione dei dati, fasce d'età e condizioni d'uso.

### 17.5 Prove funzionali significative

Controllare la rotazione, le autorizzazioni e il calcolo dei punti. Verificare che un errore o una scadenza attivino l'avviso una sola volta e che la ripresa sia automatica. Provare le esclusioni, il congelamento dei media e il ripristino dei tempi. Ripetere una prova, annullarla e verificare che restino i punti precedenti. Collaudare a parte le conferme delle prove di squadra, il voto di pausa e la separazione fra partite.

Integrazione con PostgreSQL reale, più browser/dispositivi e riavvio del backend. Test end-to-end con APK TV e, nella fase hardware, due ESP32. Simulazioni non sostituiscono le misure radio e i test su TV reali.

## 18. Dimensionamento e criteri di accettazione proposti

**Profilo personale di riferimento:** 2–6 squadre, fino a 24 giocatori, una regia e una TV per partita. **Requisito:** N partite indipendenti. Il primo benchmark proposto resta di 10 stanze contemporanee su hardware dichiarato, con limiti configurabili. N e i tempi sono capacità da misurare, non promesse di carico illimitato.

| Criterio | Verifica proposta |
| --- | --- |
| Ordine prenotazioni | Ordine autorevole registrato e confronto fra istante di pressione misurato e ricezione; nessuna promessa di precisione assoluta |
| Realtime cloud | p95 entro 500 ms nel profilo di rete dichiarato, con RTT riportato |
| Prenotazioni concorrenti | Un solo vincitore valido per finestra; telefoni non ufficiali respinti; nessun doppio punto |
| Verdetto automatico | Correttezza, penalità e ripresa dopo 1,5 secondi senza rivelare risposte errate |
| Ripeti prova | Squadra successiva, stesso gioco, stessa fonte, carta nuova, punteggi precedenti conservati |
| Consensi | Accordo per le prove di squadra, annullamento unanime, pausa a maggioranza stretta e Riprendi di tutti dopo una pausa |
| Pausa respinta | Ripresa dal valore congelato e -1 applicato una sola volta |
| Esclusione temporanea | Numero di finestre configurato, rientro e almeno una squadra ammessa |
| Morphing | Un'immagine al secondo. Prenotazione e avviso fermano immagini e tempo totale. Ripresa automatica dopo un errore |
| Profili di visibilità | Ogni modulo ha matrice modificabile; Taboo può mostrare le vietate a tutti i componenti avversari |
| Riconnessione | Vista coerente entro 5 s dal ripristino del canale nel banco di riferimento |
| Timer | Congelamento e ripresa coerenti, senza consumare il periodo di voto; accuratezza visiva misurata sul banco dichiarato |
| Riservatezza | Soluzioni assenti da payload, storage e cache dei ruoli non autorizzati |
| Predisposizione offline | Contratti portabili e dipendenze cloud isolate; partita senza WAN da collaudare in una fase futura |
| Indisponibilità AI | Timer fermo e possibilità di riprovare la stessa prova, senza cambiare fonte |
| Ripristino server | Punti, tempi, indice morphing e consensi conservati; recupero in fermo tecnico |
| Autenticazione | Creazione/avvio/sospensione/ripresa anonimi respinti; ospiti e dispositivi limitati ai propri permessi |
| Più partite | N stanze nel carico concordato senza diffusione di contenuti o comandi tra stanze |
| Sospensione persistente | Chiusura client e riavvio backend conservano punti, tempi, turni, media e consensi; una sola ripresa attiva |
| Sicurezza | Controlli ASVS applicabili tracciati, DAST autenticato, prove realtime e difetti classificati |
| PWA | Installazione/riapertura verificate sui telefoni dichiarati supportati |
| APK TV | Installazione firmata e uso D-pad su Android TV e Fire OS identificati; Vega OS escluso dal binario APK |
| ESP32 | Firmware ESP-IDF senza Arduino, modalità dichiarate e banco con due dispositivi nella fase dedicata |
| Disegno | Tratti e checkpoint recuperabili senza inviare il soggetto ai solutori |
| Manutenibilità | Nuovo modulo aggiunto tramite i contratti senza riscrivere la turnazione |

La misurazione registra server, browser, dispositivi, Wi-Fi e numero di connessioni. Il tempo del feedback locale sul telefono non viene confuso con la conferma autorevole. Android/iOS in background, TV e reti ospiti saranno scenari espliciti del collaudo.

## 19. Piano di sviluppo e uso degli agenti

### 19.1 Incrementi dopo la validazione

| Fase | Consegna | Condizione di completamento |
| --- | --- | --- |
| 0 — Prove che guidano l'architettura | Accesso Plus autorizzato, APK TV sui target scelti, contratto ESP-IDF e confronto dei trasporti, modello delle minacce | Vincoli e punti aperti registrati prima del codice esteso |
| 1 — Fondazione | .NET 10, PostgreSQL, React, account, isolamento stanze, HTTPS/WSS, migrazioni, CI e checkpoint | Avvio riproducibile, più partite e permessi verificati |
| 2 — Partita completa iniziale | Quiz, telefono ufficiale, consensi, punti, timer, sospensione/ripresa e prima vista APK TV | Partita giocabile e recuperabile dopo riavvio |
| 3 — ESP32 minimo | Firmware ESP-IDF generico, pulsante/buzzer, protocollo e due moduli reali | Associazione sicura e misure comparate di prenotazione |
| 4 — Multigioco | Taboo, disegno e morphing, con matrici per gioco | Partite miste e timeline congelabile senza diffusione di segreti |
| 5 — AI e contenuti | Archivi revisionabili, piano autorizzato e generazione guidata | Fonti vincolanti e blocco verificato in caso di indisponibilità |
| 6 — Consolidamento | DAST autenticato, test negativi, prove di carico/ripristino, verifica TV/IoT e documentazione | Gate di sicurezza/affidabilità soddisfatti e limiti dichiarati |
| Futuro — Offline | Server locale, pacchetti/media e sincronizzazione | Partita senza WAN collaudata nella fase dedicata |
| Futuro — Pubblico ed espansioni | Provider API, gestione del servizio, nuovi giochi e tabellone | Riesame prima della distribuzione pubblica |

La progettazione ESP32 e APK è già inclusa nel documento. Le fasi sono incrementi verificabili, non stime di calendario. L'offline resta predisposto senza diventare una condizione per il primo rilascio online.

### 19.2 Organizzazione del lavoro

La [nota di sviluppo](SVILUPPO.md) raccoglie le indicazioni su delega, coordinamento, modelli e costi.

## 20. Decisioni confermate e punti da validare

### 20.1 Decisioni recepite dalle note dell'utente

| ID | Decisione confermata |
| --- | --- |
| C01 | Offline soltanto predisposto in questa fase; realizzazione futura |
| C02 | Attori: squadra esecutrice e componenti; avversarie e componenti; esecutore salvo prove collettive |
| C03 | Destinatario individuale possibile per uno contro uno, modalità da evitare nella selezione iniziale |
| C04 | Matrice configurabile e modificabile per ciascun gioco; Taboo deve poter mostrare le vietate a tutte le avversarie |
| C05 | Accordo tra avversaria ed esecutrice per le prove di squadra, con le regole specifiche di Parole vietate |
| C06 | Annullamento proposto da un'avversaria e accettato da tutte le squadre, inclusa quella che ha giocato |
| C07 | La regia può prenotare per ogni squadra da un solo dispositivo. In alternativa prenota il telefono ufficiale di ogni squadra |
| C08 | Tempo di risposta configurabile per tipo di gioco |
| C09 | Esclusione opzionale per le successive finestre nella stessa prova. Almeno una squadra resta ammessa |
| C10 | Massima precisione possibile sulle pressioni; futuro confronto con ESP32 |
| C11 | Pausa richiesta da una squadra: timer subito congelato e maggioranza stretta per approvarla |
| C12 | Pausa respinta: -1 alla proponente e ripresa dal valore congelato, senza sottrarre il tempo del voto |
| C13 | Riprendi di tutte le squadre dopo una pausa approvata. Ripresa automatica dopo risposta errata o scaduta |
| C14 | Morphing da una maschera a un volto da riconoscere, un'immagine al secondo |
| C15 | Prenotazione nel morphing: fermi immagini e timer totale; parte il tempo di risposta |
| C16 | N partite indipendenti e organizzatore autenticato obbligatorio per crearle/avviarle |
| C17 | Possibilità di sospendere in modo persistente e riprendere una partita |
| C18 | Autenticazione, HTTPS/WSS e verifiche di sicurezza come requisiti del rilascio |
| C19 | Piano dell'utente: ChatGPT Plus; uso personale desiderato attraverso integrazione autorizzata, non password gestita dall'app |
| C20 | Progettazione ESP32 inclusa ora: un pulsante e buzzer, firmware Espressif ESP-IDF senza Arduino |
| C21 | Target ESP32 generico Wi-Fi/Bluetooth; pin, collegamenti e compilazione specifica successivi |
| C22 | Modalità del modulo: risposta, buzz e timer; precisione temporale da studiare e misurare |
| C23 | Preferenza per .NET 10 LTS e React, con APK TV per Android TV e Fire OS supportati |
| C24 | Accesso ospiti con soprannome, senza account per le squadre |
| C25 | Risorse personali riutilizzabili e revocabili, con telefono e browser TV disponibili |
| C26 | Soluzioni scritte dal telefono ufficiale nelle prove pubbliche che lo prevedono, frase unica esatta in Scova la parola, risposte a voce in tutte e quattro le prove di squadra |
| C27 | Archivi separati per gioco, nessuna carta iniziale, scelta esplicita della fonte e guida della generazione durante la partita |
| C28 | Verdetto automatico nelle sette prove con prenotazione, avviso di errore di 1,5 secondi e riapertura automatica |
| C29 | Ripetizione di una prova pubblica dalla regia con nuova carta, rotazione al turno successivo e punti conservati |

Lo sviluppo è stato autorizzato dopo la raccolta delle conferme. Le decisioni ancora aperte vanno verificate durante le prove.

### 20.2 Proposte ancora da validare

| ID | Decisione | Proposta corrente | Quando serve |
| --- | --- | --- | --- |
| D01 | Pubblico iniziale | Gruppo in presenza, interfaccia italiana | Fondazione |
| D02 | Architettura | Mantenere .NET 10 LTS e React secondo preferenza; PostgreSQL 18, monolite modulare e SignalR restano nella proposta complessiva | Fondazione |
| D03 | Account e identità | Organizzatore autenticato obbligatorio; componenti con account oppure sessione ospite limitata; identità squadra separata | Modello utenti |
| D04 | ChatGPT Plus personale | Prova ufficiale di consenso/inferenza e idoneità dell'installazione; API normali separate e nessun credito API Plus presunto | Prima dell'AI |
| D05 | Console e comandi di consenso | Telefono ufficiale anche per proposte, voti, accettazioni e Riprendi | Prima del quiz |
| D06 | Punteggi | +3 corrente, +2 altre, -1 errore, negativi ammessi; -1 pausa respinta già confermato | Prima del quiz |
| D07 | Fine partita e turnazione | Giri completi, senza cambio del prossimo turno in base al vincitore pubblico | Prima partita |
| D08 | Profili di visibilità | Matrici iniziali della sezione 6, in particolare visibilità dell'obiettivo alle avversarie | Prima dei moduli |
| D09 | Disegno | Digitale e variante fisica | Prima del modulo |
| D10 | Qualità AI | Mazzi approvati, generazione guidata e annullamento unanime in caso di carta difettosa | Collaudo dei contenuti |
| D11 | TV | APK Android TV/Fire OS; prototipo Kotlin/WebView React, telecomando e modello esatto della Fire Stick; Vega OS distinto | Prima del client TV |
| D12 | Contenuti | Fasce d'età, argomenti, difficoltà e volti del morphing | Prima dei mazzi |
| D13 | Licenza | Conservare GPL v3 attualmente presente | Distribuzione |
| D14 | Evoluzione offline | Eventuale PC host, LAN e certificati | Soltanto nella futura fase offline |
| D15 | Sospensione amministrativa | Proprietario/delegato autorizzato, checkpoint e audit; distinta dalla pausa competitiva | Prima partita completa |
| D16 | Trasporto ESP32 | Confrontare Wi-Fi diretto e coordinatore locale via ESP-NOW/BLE; scelta su misure | Prototipo hardware |
| D17 | APK TV | Confermare contenitore React dopo prova di media, lifecycle e telecomando su hardware reale | Prima dei moduli TV |
| D18 | Organizzazione dello sviluppo | [Nota separata](SVILUPPO.md) | Rivedere a ogni incremento |

### 20.3 Dettagli operativi ancora aperti

| ID | Punto da definire | Vincolo già fissato |
| --- | --- | --- |
| O01 | Durata delle votazioni e conseguenza dei voti mancanti/disconnessioni | Soglie di maggioranza/unanimità non ridotte implicitamente |
| O02 | Gestione di una disconnessione durante una pausa approvata | Per riprendere resta richiesta la conferma di tutte le squadre |
| O03 | Disaccordo prolungato sull'esito di una prova di squadra | Serve l'accordo tra le due squadre coinvolte |
| O04 | Bilanciamento delle penalità | L'annullamento compensa i risultati della prova corrente. La penalità per pausa respinta resta valida |
| O05 | Tempi durante accordo delle singole carte nelle prove senza prenotazione | Profilo per tipo di gioco; nessuna pausa unilaterale dell'organizzatore |
| O06 | Numero immagini e tempo totale del morphing, formati e recupero del prototipo | Passo di 1 s e fermo completo alla prenotazione confermati |
| O07 | Gestione del timer di risposta se viene richiesta una pausa | Proposta: congelarlo insieme al resto |
| O08 | Uscita definitiva di una squadra e trasferimento della console | Almeno due squadre per le regole attuali; consensi validi per squadra |
| O09 | Numero N iniziale e risorse dell'hosting | Più partite isolate, limiti configurabili e capacità provata |
| O10 | Poteri di sospensione e ripartenza di un consenso incompleto | Identità autorizzata, checkpoint e nessuna cancellazione degli esiti |
| O11 | Accesso Plus utilizzabile nella concreta installazione | Account Plus noto; consenso, quote e tipo di client da collaudare |
| O12 | Significato esatto delle modalità Risposta e Timer del singolo pulsante | Nessun cambiamento implicito delle regole di prenotazione |
| O13 | Precisione richiesta e regola per pressioni indistinguibili | Un solo arbitratore tecnico per finestra; soglie determinate con misure |
| O14 | Modello e OS della Fire Stick | APK su Fire OS, pacchetto diverso su Vega OS |
| O15 | Specializzazione ESP32, buzzer e alimentazione | Per ora modello logico generico; niente pin o eFuse universali |

### Registro di validazione

- [x] Note e chiarimenti dell'utente integrati fino alla versione 0.3 del 13 dicembre 2026.
- [x] Offline ricondotto alla sola predisposizione.
- [x] Regole di consenso, telefono ufficiale e morphing registrate.
- [x] N partite, identità, sospensione e verifiche di sicurezza aggiunte ai requisiti.
- [x] Progettazione ESP-IDF generica e client APK TV aggiunti al piano.
- [ ] Visione e perimetro della prima versione approvati complessivamente.
- [ ] Architettura proposta approvata.
- [ ] Profili iniziali di gioco, visibilità e punteggi approvati.
- [ ] Dettagli operativi necessari alla prima implementazione risolti.
- [ ] Strategia AI personale e futura strategia API approvate.
- [ ] Avvio del progetto software autorizzato dall'utente.

**Stato attuale:** versione 0.3 aggiornata con le richieste del 13 dicembre 2026, ancora in bozza. Nessuna implementazione software o prova di sicurezza/hardware dichiarata eseguita.

## 21. Rischi concreti e contromisure progettuali

| Rischio | Effetto | Risposta prevista |
| --- | --- | --- |
| Flusso ChatGPT non idoneo | Generazione con abbonamento indisponibile | Verificare il collegamento prima della serata o scegliere mazzi già preparati |
| Quiz AI plausibile ma errato | Esito automatico basato su una soluzione difettosa | Revisione, annullamento unanime e correzione della carta |
| Soluzione o fotogramma futuro inviato a ruolo errato | Attività compromessa | Matrici server, controllo di URL/payload/cache |
| Modifica visibilità durante la prova | Segreto già visto e non revocabile | Versioni e applicazione alle attività successive |
| Confusione tra i tre tipi di consenso | Esito o fermo applicati con soglia errata | Procedure distinte e verifiche dedicate |
| Squadra che non vota o non invia Riprendi | Attesa prolungata | Stato consensi visibile; politica assenze da definire |
| Pause ripetute per guadagnare tempo di discussione | Disturbo della partita | -1 se respinte; eventuali limiti antiabuso da valutare senza cambiare il fermo confermato |
| Telefono ufficiale perso/sospeso | Squadra impossibilitata a prenotare | Trasferimento autorizzato, revoca del precedente e riallineamento |
| Accesso tra partite diverse | Dati o comandi di un'altra stanza esposti | Autorizzazione server per partita e prove negative |
| Sospensione incompleta o doppia ripresa | Perdita stato o autorità concorrenti | Commit del checkpoint, versioni e proprietà esclusiva |
| Confusione tra Plus e API | Collegamento o consumo non disponibili | Verificare il piano personale e le sue quote |
| Fire Stick con OS incompatibile | APK non installabile | Identificare Fire OS/Vega OS prima della build di riferimento |
| Delega locale e cloud concorrenti | Due assegnazioni di prenotazione | Finestra con una sola autorità tecnica e capacità revocabile |
| Fiducia eccessiva negli scanner | Difetti logici non rilevati | ASVS applicabile, DAST autenticato, prove manuali e limiti dichiarati |
| Caduta Internet nel rilascio online | Gioco non autonomo | Attesa e riconnessione; offline esplicitamente rinviato |
| TV con browser insufficiente | Vista non usabile | Hardware reale, HDMI e contenitore TV successivo |
| Gara fra comandi o voti ripetuti | Doppie prenotazioni/penalità | Transazioni, versioni e idempotenza |
| Latenze diverse tra canali | Ordine di pressione percepito come ingiusto | Misure e confronto telefoni/ESP32, senza promettere ordine fisico perfetto |
| Complessità eccessiva iniziale | Ritardo nel gioco utilizzabile | Quiz online completo, poi moduli e capacità future |

I rischi relativi a certificati LAN, pacchetti mancanti e sincronizzazione verranno affrontati nella futura fase offline; ora ne restano predisposti i confini.

## 22. Fonti tecniche e verifiche

Fonti iniziali consultate il **16 novembre 2026**; verifiche aggiuntive per .NET, ChatGPT Plus/API, agenti, ESP-IDF, sicurezza e TV svolte il **13 dicembre 2026**. Le regole e le scelte di progetto restano distinte dalle capacità documentate delle tecnologie. I riferimenti non sostituiscono il collaudo.

| Rif. | Fonte | Uso nel progetto |
| --- | --- | --- |
| S1 | [Microsoft — politica di supporto .NET](https://dotnet.microsoft.com/en-us/platform/support/policy) | Scelta di una base LTS supportata |
| S2 | [PostgreSQL — politica delle versioni](https://www.postgresql.org/support/versioning/) | Versione supportata e aggiornamenti |
| S3 | [Microsoft — introduzione a SignalR](https://learn.microsoft.com/en-us/aspnet/core/signalr/introduction?view=aspnetcore-10.0) | Trasporti e comunicazione realtime |
| S4 | [Microsoft — autenticazione SignalR](https://learn.microsoft.com/en-us/aspnet/core/signalr/authn-and-authz?view=aspnetcore-10.0) e [utenti/gruppi](https://learn.microsoft.com/en-us/aspnet/core/signalr/groups?view=aspnetcore-10.0) | Autorizzazione, connessioni e instradamento |
| S5 | [MDN — installabilità PWA](https://developer.mozilla.org/en-US/docs/Web/Progressive_web_apps/Guides/Making_PWAs_installable) e [service worker](https://developer.mozilla.org/en-US/docs/Web/API/Service_Worker_API/Using_Service_Workers) | HTTPS, cache e disponibilità offline |
| S6 | [OpenAI — Sign in with ChatGPT quickstart](https://developers.openai.com/siwc/quickstart) | Identità, consenso e disponibilità |
| S7 | [OpenAI — integrazione in app open source e progetti locali](https://developers.openai.com/cookbook/articles/sign-in-with-chatgpt) | Possibilità di uso del piano e vincoli di distribuzione |
| S8 | [OpenAI — fatturazione ChatGPT e API](https://help.openai.com/en/articles/9039756-managing-billing-for-chatgpt-and-the-api-platform) | Distinzione fra abbonamento e API |
| S9 | [Espressif — ESP-MQTT](https://docs.espressif.com/projects/esp-idf/en/stable/esp32/api-reference/protocols/mqtt.html) | Riferimento iniziale per l'alternativa MQTT |
| S10 | [OpenAI — ChatGPT Plus](https://help.openai.com/en/articles/6950777-what-is-chatgpt-plus) | Piano, API separate e uso autorizzato in strumenti partecipanti |
| S11 | [OpenAI — crediti API per abbonamenti idonei](https://developers.openai.com/api/docs/guides/chatgpt-api-credits) | Beneficio API distinto dal piano Plus dichiarato |
| S12 | [Espressif — avvio con ESP-IDF](https://docs.espressif.com/projects/esp-idf/en/stable/esp32/get-started/) | Framework e target firmware |
| S13 | [Espressif — ESP-NOW](https://docs.espressif.com/projects/esp-idf/en/stable/esp32/api-reference/network/esp_now.html) | Radio, ACK e duplicazioni |
| S14 | [Espressif — ESP Timer](https://docs.espressif.com/projects/esp-idf/en/stable/esp32/api-reference/system/esp_timer.html) | Timestamp e acquisizione temporale |
| S15 | [Espressif — sicurezza](https://docs.espressif.com/projects/esp-idf/en/stable/esp32/security/security.html) | Identità, firmware e protezione credenziali |
| S16 | [OWASP — ASVS](https://asvs.owasp.org/) | Requisiti verificabili di sicurezza |
| S17 | [ZAP — full scan](https://www.zaproxy.org/docs/docker/full-scan/) | DAST attivo e autenticato |
| S18 | [OWASP — sicurezza WebSocket](https://cheatsheetseries.owasp.org/cheatsheets/WebSocket_Security_Cheat_Sheet.html) | Controlli specifici realtime |
| S19 | [OpenAI — code generation](https://developers.openai.com/api/docs/guides/code-generation) | Scelta proposta dei modelli per il lavoro |
| S20 | [OpenAI — subagents](https://learn.chatgpt.com/docs/agent-configuration/subagents) e [modelli](https://learn.chatgpt.com/docs/models) | Orchestrazione, disponibilità e consumo |
| S21 | [Android — hardware TV](https://developer.android.com/training/tv/get-started/hardware) | Telecomando e vincoli del dispositivo |
| S22 | [Amazon — binari Fire OS e Vega OS](https://developer.amazon.com/docs/app-submission/submitting-apps-to-amazon-appstore) | APK/AAB e VPKG distinti |

## 23. Cronologia del documento

| Versione | Data | Modifica |
| --- | --- | --- |
| 0.1 | 16 novembre 2026 | Prima proposta di gioco, architettura, offline, AI, qualità carte, dispositivi e piano |
| 0.2 | 16 novembre 2026 | Integrazione delle note: offline solo predisposto; attori e matrici per gioco; telefono ufficiale; accordo bilaterale, annullamento unanime, pausa a maggioranza stretta; esclusione di una sola finestra; morphing di volti a 1 immagine/s con fermo di immagini e timer totale |
| 0.3 | 13 dicembre 2026 | N partite, identità e HTTPS/WSS, checkpoint/sospensione, piano Plus e API distinti, sicurezza verificabile, ESP32 ESP-IDF generico e modalità radio, APK Android TV/Fire OS e distinzione Vega, proposta di sviluppo con agenti |
| 0.4 | 13 dicembre 2026 | Avvio dello sviluppo autorizzato, collegamenti a sorgenti, istruzioni, collaudo e limiti del prototipo |
| 0.5 | 14 dicembre 2026 | Registro dei pulsanti riutilizzabili, configurazione TLS e proxy, conservazione e separazione della nota di sviluppo |
| 0.6 | 15 dicembre 2026 | Ospiti, prove, risposte scritte, tabellone e risorse personali |
| 0.7 | 18 dicembre 2026 | Carte e archivi per gioco, rimozione dei mazzi iniziali, scelta delle fonti e guida delle prossime prove AI |
| 0.8 | 18 dicembre 2026 | Valutazione automatica delle prove a prenotazione, ripresa dopo errore e ripetizione dalla regia |

Il documento viene aggiornato a seguito della revisione dell'utente. Le decisioni architetturali significative verranno registrate in ADR collegati, mantenendo questa pagina come quadro generale del prodotto. La prossima validazione riguarda la versione corrente e i punti ancora aperti della sezione 20.
