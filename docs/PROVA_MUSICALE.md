# Indovina la canzone

Per il controllo automatico dal server usa [Telecomando Echo](../tools/alexa/SERVER.md). Ogni organizzatore collega il suo dispositivo, sceglie la partita e salva il proprio elenco di titoli. In alternativa usa il [connettore sul PC](../tools/alexa/README.md). Scegli un solo lettore per prova.

Le fonti disponibili sono **Catalogo del lettore**, **Archivio canzoni approvate** e **AI dinamica · ChatGPT**. La prima usa i brani che hai reso disponibili sul lettore. La seconda usa le schede che hai preparato o che sono state condivise con te. La terza richiede il piano personale e il consenso per la modalità scelta. Il gioco non include una raccolta di canzoni.

## Giocare con le schede già pronte

1. In **Carte e archivi → Canzoni** apri un nuovo lotto. Imposta tema, pubblico, eventuale genere e decennio. Scegli la difficoltà fissa o le percentuali per quella mista. Premi **Aggiungi alla coda**. L’elenco mostra subito titolo e artista.
2. Verifica gli indizi e le curiosità. Puoi approvare una scheda alla volta oppure scegliere l’[approvazione a fine coda](../README.md#approvazione-a-fine-coda). **Selettiva** lascia il brano in bozza se mancano sia la corrispondenza esatta nel catalogo Amazon Music sia la conferma manuale. **Automatica** può approvare anche i brani privi di verifica musicale. Le schede ritirate, rigenerate o modificate in bozza richiedono sempre una decisione individuale.
3. Per giocare senza audio scegli la prova dei personaggi con **Canzoni dagli indizi**. Si indovina il titolo, con un massimo di cinque punti al primo indizio e un punto all’ultimo. La prenotazione ferma la rivelazione. Artista e curiosità appaiono alla soluzione.
4. Per l’ascolto scegli **Indovina la canzone → Archivio canzoni approvate**, un lettore e il consenso alla riproduzione. Con un lettore locale serve un file autorizzato di durata sufficiente con titolo e artista corrispondenti. Per Echo basta una scheda approvata. Il controllo preventivo di titolo e artista su Amazon Music è facoltativo.
5. Le due opzioni si possono combinare sul tabellone. Servono abbastanza brani distinti per i turni programmati.

La preparazione non invia comandi a Echo. La ricerca automatica è disattivata per impostazione predefinita e richiede [accesso specifico al catalogo Amazon Music](AMAZON_CATALOGO.md). Apri **Verifica Amazon Music (facoltativa)** nella scheda. Se il catalogo è configurato, usa **Verifica senza riprodurre**. Puoi anche scegliere **Cerca su Amazon Music** e, dopo aver controllato titolo e artista, spuntare la casella e premere **Conferma verifica manuale**. Modificare titolo o artista invalida la verifica precedente. Il risultato della ricerca non garantisce la versione scelta da Alexa al momento della riproduzione.

### Se Alexa trova un altro brano

Il connettore controlla titolo e artista all’avvio. Se non riesce a confermare il brano richiesto, tenta di fermare il lettore e segnala un errore. La partita si sospende senza avviare il tempo né assegnare punti. La regia può riprovare con **Riprendi partita**. Un telefono ufficiale può selezionare **Chiedi annullamento**. Se tutte le squadre sono d’accordo, la prova viene annullata senza punti. Il gioco non accetta come soluzione il titolo di una canzone diversa.

## Brani scelti da ChatGPT per Echo

1. Collega il piano personale in **Carte e archivi → Configurazione AI**. In **Le mie risorse → Telecomando Echo** associa Echo e assegnalo alla partita. Per la scelta libera puoi lasciare la lista vuota.
2. Collega la TV. Scegli **Indovina la canzone** nel turno singolo oppure includila nel tabellone.
3. Come fonte scegli **AI dinamica · ChatGPT**, seleziona il lettore Echo e lascia **Scelta libera su Amazon Music**. In alternativa, **Solo dalla lista salvata** limita la scelta ai brani preparati.
4. Imposta tema, difficoltà e pubblico. Per esempio, usa come tema «Pop italiano anni Novanta, singoli da classifica». Sul tabellone usa **Guida le prossime prove AI** per modificare le istruzioni delle prossime scelte.
5. Autorizza la riproduzione e avvia. Per ogni turno musicale ChatGPT propone e revisiona un brano. Nella scelta libera riceve fino a 100 coppie titolo e artista già giocate come esclusioni. La lista salvata resta privata e invariata. Se la generazione fallisce la prova resta in attesa, anche con una lista salvata disponibile. Controlla il collegamento al piano personale e riprova.

Alexa cerca il brano su Amazon Music. Disponibilità, versione e contenuto effettivo dipendono dal servizio. Per controllare in anticipo cosa può partire, usa la lista salvata. Se Alexa non conferma titolo, artista o avvio, la partita si sospende senza penalità. Il ripristino conserva la stessa carta.

## Avvio e risposte

Il connettore Echo verifica titolo e artista e attende fino a 15 secondi dopo la richiesta accettata. Il tempo di gioco parte solo dopo la conferma, con audio attivo, posizione entro i primi due secondi e durata residua sufficiente. Negli ascolti manuali la regia mostra al proprietario le eventuali differenze tra richiesta e riproduzione, senza cambiare la lista.

Per la risposta dei giocatori vale il titolo. Si può aggiungere o omettere un articolo italiano iniziale (il, lo, la, i, gli, le, un, uno, una, l’, un’). Resta ammesso un solo refuso in una parola di almeno cinque lettere, anche insieme alla differenza di articolo. Per «La notte serena» valgono «Notte serena» e «Notte serna». «La notte» è incompleto. I numeri richiedono un confronto esatto. Il server assegna i punti appena riconosce il titolo.

## Alternativa con file locali

Il tabellone resta sulla TV. Un computer separato riproduce i file locali su una cassa o su un Echo già abbinato via Bluetooth. I telefoni e la TV non ricevono audio. Usa solo brani per cui hai i diritti necessari. Questa modalità non utilizza il catalogo di Amazon Music, né credenziali Amazon o comandi vocali. La [proposta iniziale](PROGETTO_INDOVINA_CANZONE_ALEXA.md) descrive anche l’accesso al catalogo Amazon Music, che non è usato direttamente dal telecomando.

## Musica in simulazione

1. In **Regia → Le mie risorse → Lettori audio** registra un lettore locale. Apri `/audio` in un’altra finestra, inserisci il codice e carica file autorizzati nel formato `Titolo - Artista.wav`. Premi **Attiva lettore**. Il suono di prova e i brani saranno udibili.
2. In **Simula una partita** includi almeno una TV e lasciala aperta. Scegli **Indovina la canzone** in regia manuale o includila nel tabellone. Seleziona il lettore locale e una fonte. Echo è disabilitato nelle simulazioni.
3. Seleziona **Autorizzo la riproduzione sul lettore locale in simulazione**. Il consenso vale per i turni musicali programmati e per **Ripeti prova** con la stessa fonte e lo stesso lettore. Se usi le schede approvate conferma anche la riproduzione automatica dei brani. Per la scelta AI autorizza separatamente l’invio di titoli e artisti a ChatGPT.
4. Verifica che il lettore si fermi alla prenotazione e riparta dopo un errore. Per provare le sole schede senza riprodurre audio scegli **Indovina chi sono → Canzoni dagli indizi**.

## Prova in salotto

1. In **Regia → Le mie risorse → Lettori audio**, registra un lettore. Conserva in privato il codice mostrato una sola volta.
2. Prepara da 1 a 100 file MP3, OGG o WAV nel formato `Titolo - Artista.wav`, lunghi da 30 secondi a un'ora. Il browser deve supportare il formato. Scegli brani più lunghi del tempo totale per lasciare margine alle pause.
3. Sul computer collegato alle casse apri `/audio` sullo stesso dominio HTTPS, inserisci il codice e seleziona i file. Premi **Attiva lettore** e verifica il suono di prova. Tieni la finestra in primo piano e lo schermo fuori dalla vista dei giocatori. Disattiva la sospensione automatica.
4. Associa la TV e verifica che mostri la partita. Seleziona **Indovina la canzone**, il lettore e le durate. I valori iniziali sono 30 secondi di ascolto e 12 per la risposta. Il server estrae un brano abbastanza lungo, evitando di ripetere una coppia titolo e artista nella partita.
5. Prenota dal telefono ufficiale o dal pulsante della squadra. Il tempo totale si congela alla prima prenotazione accettata. Il tempo per scrivere il titolo parte quando il browser conferma la pausa. Il nome dell'artista da solo non vale. Il confronto automatico tollera un piccolo refuso.
6. Invia una risposta errata. Dopo 1,5 secondi il server chiede al lettore di ripartire e attende la conferma audio prima di riaprire le prenotazioni. Prova poi con una risposta corretta. La squadra di turno guadagna 3 punti, le altre 2. Per impostazione iniziale un errore costa 1 punto. Alla chiusura controlla titolo e artista sulla TV. Dopo un annullamento la soluzione resta nascosta.

## Interruzione e ripresa

La regia può sospendere la prova. Il server sospende anche in caso di errore del lettore, perdita della TV o mancata conferma entro 8 secondi per avvio e ripresa o 2 per pausa. Il fermo tecnico non assegna penalità. Prima di procedere controlla che la cassa sia effettivamente silenziosa. Una conferma del browser non misura la latenza Bluetooth.

Una sola partita per volta può usare il lettore. La prenotazione del lettore resta attiva fino alla conferma di stop. Se il computer si è scollegato, arresta il vecchio lettore, attendi la sospensione e almeno 5 secondi, riapri la pagina con lo stesso codice e seleziona gli stessi file nello stesso ordine. Attendi lo stop confermato e riprendi dalla regia. Il sistema confronta titolo, artista e durata, senza ispezionare il contenuto audio sul server. Se il lettore è irrecuperabile, fermalo fisicamente e revocalo in regia. Per chiudere la prova sospesa un'avversaria propone l'annullamento e tutte le squadre lo approvano.

Il catalogo trasmette titolo, artista e durata al server tramite HTTPS. I file restano sul computer. Il codice del lettore è distinto dall'account e resta nella memoria della pagina durante l'uso. Il server ne conserva l'impronta. Revocare il lettore elimina il suo catalogo, mentre le carte già giocate restano nello stato delle partite.

## Cosa misurare sul dispositivo reale

Misura il ritardo tra prenotazione e silenzio, verifica che nessun display o annuncio anticipi il titolo e prova perdita della rete, riavvio e due pressioni quasi simultanee. Il lettore interroga il server ogni 450 ms circa. Per valutare una gara reale conta anche il ritardo della connessione e dell'uscita audio. I test automatici sono descritti in [Collaudo](COLLAUDO.md).
