# Indovina la canzone

La TV mostra la prova. Il telecomando Echo dell’organizzatore riproduce la musica sul dispositivo o gruppo scelto in Amazon Music.

## Prima della partita

1. Apri **Regia → Le mie risorse → Telecomando Echo**. Se il telecomando è già associato, mantieni il collegamento. Per una nuova installazione segui la [configurazione del connettore .NET sul server](../tools/alexa-dotnet/README.md). Aggiorna insieme il gioco e il connettore che utilizzi.
2. Controlla l’uscita. Con **Cambia uscita** puoi scegliere e confermare un Echo o un gruppo online. Nel caso di un gruppo il suono raggiunge tutti i suoi altoparlanti. L’assegnazione della partita serve solo alle risposte vocali con la Skill Alexa.
3. Associa la TV e tienila aperta. In regia manuale o nel tabellone scegli **Indovina la canzone**. Se hai un solo telecomando disponibile la regia lo seleziona. Se ne hai più di uno, scegli quello da usare.
4. Scegli la fonte e la difficoltà. La riproduzione è preselezionata e puoi togliere la spunta per bloccare l’avvio. Con **AI dinamica** devi autorizzare separatamente l’invio a ChatGPT dei titoli e degli artisti già giocati. Controlla volume e uscita prima di avviare la partita. La prova prevede 45 secondi di ascolto e 25 secondi per rispondere.

## Preparare le schede

1. In **Carte e archivi → Generazione → Canzoni** apri un nuovo lotto. Imposta tema, pubblico, eventuale genere e decennio. Scegli la difficoltà fissa o le percentuali per quella mista. Premi **Aggiungi alla coda**. Apri **Rivedi carte** per vedere titolo e artista.
2. Verifica gli indizi e le curiosità. Puoi approvare una scheda alla volta, usare [Approva tutte](../README.md#approvazione-rapida) per le bozze idonee anche senza verifica musicale oppure scegliere l’[approvazione a fine coda](../README.md#approvazione-a-fine-coda). **Selettiva** lascia il brano in bozza se mancano sia la corrispondenza esatta nel catalogo Amazon Music sia la conferma manuale. **Automatica** può approvare anche i brani privi di verifica musicale. Le schede ritirate, rigenerate o modificate in bozza richiedono sempre una decisione individuale.

In coda, con approvazione manuale o selettiva, **Verifica su Amazon Music** apre la griglia delle bozze musicali da controllare. La verifica passa al brano successivo quando quello corrente risulta confermato. Puoi cambiare il filtro **Amazon Music** per tornare a tutti i brani. Torna nella coda e aggiorna il riepilogo prima di approvare.

La preparazione non invia comandi a Echo. La ricerca automatica è disattivata per impostazione predefinita e richiede [accesso specifico al catalogo Amazon Music](AMAZON_CATALOGO.md). Apri **Verifica Amazon Music (facoltativa)** nella scheda. Se il catalogo è configurato, usa **Verifica senza riprodurre**. Puoi anche scegliere **Cerca su Amazon Music** e, dopo aver controllato titolo e artista, spuntare la casella e premere **Conferma verifica manuale**. Modificare titolo o artista invalida la verifica precedente. Il risultato della ricerca non garantisce la versione scelta da Alexa al momento della riproduzione.

## Scegliere i brani

- **Archivio canzoni approvate** pesca fra le schede approvate dei mazzi selezionati. In **Carte e archivi → Generazione → Canzoni** puoi preparare e rivedere le schede. La [verifica sul catalogo Amazon](AMAZON_CATALOGO.md) è facoltativa. Con **Tutte** la pesca è casuale senza preferenze di livello. Con un livello specifico il gioco privilegia le schede più vicine.
- **AI dinamica · ChatGPT** usa il piano personale per proporre e revisionare titolo e artista a ogni turno musicale. La richiesta include le indicazioni della regia e fino a 100 titoli e artisti già giocati da evitare. **Mista** varia il livello tra facile, media e difficile. La ricerca effettiva del brano spetta ad Alexa.

Per giocare senza audio scegli **Indovina la canzone dagli indizi**. Le due modalità condividono le schede approvate. Prepara abbastanza titoli diversi per tutti i turni.

## Durante la prova

**Avvio.** Echo riceve una sola ricerca al termine del conto alla rovescia di avvio. Il tempo di ascolto parte quando il connettore conferma la riproduzione. La regia concede fino a 32 secondi per la ricerca e la conferma, purché il connettore e la TV restino online. Se la risposta alla ricerca si perde, il connettore verifica il lettore prima di dichiarare l’errore.

Se Echo dice che il brano non è disponibile, premi **Salta brano** in regia o sul telefono del caposquadra di turno. Il pulsante è disponibile durante la ricerca e anche se l’avvio viene sospeso. Scompare quando parte l’ascolto. Il gioco scarta la carta per questa partita e ignora eventuali conferme tardive di Echo. Punti e turno restano invariati.

- In modalità manuale la regia può scegliere **Prova un altro brano** o avviare un gioco diverso.
- Il tabellone prepara un altro brano per la stessa squadra. Se il mazzo è esaurito o Echo è scollegato, la regia può riprovare oppure aprire **Non ci sono altri brani?** e scegliere **Passa alla scelta manuale** per il resto della partita.

**Se Amazon Music sceglie un altro brano**, la musica continua e vale il titolo effettivamente riprodotto. Il connettore verifica che sia iniziata una nuova traccia e che la posizione avanzi su quella traccia. Durante l’ascolto la regia vede un avviso senza titolo né artista. Nell’esito tutti vedono la soluzione effettiva, con l’artista quando disponibile. Le varianti e le curiosità della carta originale vengono escluse da questa prova. La carta in archivio rimane invariata.

Per rispondere basta il titolo senza l’indicazione finale di rimasterizzazione. Ad esempio, per «La notte serena (Remastered2008)» vale anche «La notte serena». Anni e parentesi che fanno parte del titolo restano significativi. La soluzione mostra sempre il titolo completo.

**Prenotazione e ripresa.** Alla prima prenotazione si ferma il tempo di ascolto. Echo riceve la pausa e il tempo di risposta parte solo dopo due letture ferme sulla stessa posizione a distanza di almeno un secondo. Dopo un errore il connettore verifica la ripresa del brano dalla posizione salvata. La regia attende fino a otto secondi per ciascuna transizione con entrambi i timer fermi. La tolleranza sulla posizione alla conferma è di due secondi. Lo stop confermato libera il telecomando.

**Stato in ritardo.** Durante l’ascolto il connettore ricontrolla una pausa inattesa fino a tre volte in totale. Se la posizione continua ad avanzare sullo stesso brano, lascia proseguire la prova. Se trova il brano fermo all’avvio o durante l’ascolto, può inviare **Riprendi** una sola volta per attività, dopo letture coerenti e una nuova conferma dalla regia. Usa la pausa della **regia** durante il gioco. Un comando di pausa dato direttamente a Echo può sembrare un’interruzione involontaria.

Se il brano cambia dopo l’avvio, manca una conferma attendibile o il collegamento cade, la prova può essere sospesa. Controlla l’audio direttamente su Echo, fermalo se necessario e verifica la TV e il servizio sul server. Alexa può annunciare il titolo. Prova il dispositivo prima di giocare con le squadre.

## Musica in simulazione

Tieni aperta una TV simulata oppure collega il televisore con **TV reale** nel pannello del collaudo. Seleziona un telecomando libero. La casella **Autorizzo la riproduzione reale su Echo in simulazione** è già selezionata. Solo la regia può avviare la prova. Anche in simulazione la musica si sente davvero sull’uscita selezionata e la generazione può usare il piano ChatGPT.
