# Morphing e regole delle prove pubbliche

## Avviare il Morphing con i personaggi approvati

Il Morphing parte dalla maschera con il cappuccio rosso. La stessa immagine apre l’anteprima, la prova manuale e quella del tabellone. La foto finale proviene da una scheda in **Carte e archivi → Personaggi → Schede approvate**. Se hai già approvato la scheda con la sua foto, puoi usarla subito.

1. Scegli **Morphing** in regia manuale o nel tabellone. Verifica quanti personaggi sono disponibili. Puoi restringere la scelta per mazzo, ambito e categoria.
2. Se il numero è insufficiente, controlla i filtri. In **Schede approvate** puoi attivare, aggiungere o sostituire la foto. Per un ritaglio corretto allinea i cinque punti a occhi, naso, bocca e mento.
3. Il server esclude i nomi già usciti nel Morphing della partita. Ordina i candidati per vicinanza alla difficoltà richiesta e pertinenza al tema e al pubblico. A parità di criteri la scelta è casuale.
4. Prima di partire il tabellone conta i personaggi diversi necessari per i turni assegnati. Se una foto viene ritirata durante la preparazione, verifica la disponibilità e premi **Riprova**. Ogni telefono ufficiale conferma **Sono pronto** prima del conto alla rovescia. In **Solo regia** l’organizzatore registra le conferme e le azioni delle squadre.

Il server prepara l’intera sequenza prima di avviare il timer. Con 30 fotogrammi e 10 secondi finali si giocano 40 secondi. Il primo fotogramma mostra la maschera e il trentesimo mostra la foto, che resta visibile durante il finale.

TV e telefoni mostrano lo stesso fotogramma. Le squadre ammesse si prenotano e inviano la risposta tramite telefono ufficiale o regia, secondo la modalità scelta. Il server la confronta con il nome e le varianti della scheda e assegna i punti se è corretta.

## Preparare un lotto di personaggi

1. Apri **Regia → Carte e archivi → Configurazione AI** e controlla che il collegamento sia online. Il profilo sul server continua a lavorare con il browser e il PC spenti. Se usi il connettore locale, aggiornalo e tienilo acceso.
2. In **Carte e archivi → Personaggi → Nuovo lotto di personaggi con foto** indica quante schede preparare, da 1 a 1.000, con 100 come valore iniziale. Scegli la visibilità dopo l’approvazione e il modello disponibile sul tuo piano.
3. Imposta pubblico, categoria, epoca, nazionalità e indicazioni. Scegli la difficoltà del volto da 1 a 5 o **Mista**. Con il connettore aggiornato la ripartizione iniziale è 40% facile (livelli 1–2), 45% media (3) e 15% difficile (4–5). Puoi modificare le tre percentuali mantenendo il totale al 100%. Premi **Aggiungi alla coda**.
4. Scegli una proposta nella griglia. Esamina le foto, visita la fonte e verifica identità, autore e licenza. Il punteggio stima la qualità per il ritaglio. Puoi richiedere altre foto o caricarne una. Correggi i punti, prova la trasformazione dalla maschera e verifica biografia, risposte e indizi. Il mento è stimato. Il riconoscimento automatico della persona non viene eseguito.
5. **Salva dati in bozza** mantiene le correzioni testuali. Se cambi nome riparte la ricerca. Salva prima di rimandare una proposta o cambiare scheda. Foto locali e ritocchi al ritaglio vengono inviati solo per l’anteprima e l’approvazione. La conferma dei diritti si applica al singolo ritratto. **Approva e continua** o Ctrl/⌘ + Invio pubblica la carta in una transazione. **Rimanda** sposta la proposta in fondo. **Scarta e sostituisci** richiede una nuova scheda e rimette in coda un lotto già completato. Nei lotti parziali o fermati **Scarta** rimuove la proposta senza riavviare il lavoro.
6. In **Schede approvate** puoi rivedere e correggere descrizione e indizi. Il Morphing usa la foto della scheda. **Indovina chi sono** usa i cinque indizi, dal più difficile al più facile. I due giochi condividono il mazzo del personaggio.

L’anteprima del lotto usa 10 fotogrammi, uno al secondo. Rimane sul volto finale finché non scegli **Rivedi anteprima**.

### Come funziona la coda

I personaggi entrano nella stessa [coda di generazione](../README.md#coda-di-generazione) delle altre prove. Il server prepara fino a quattro schede per volta e avvia la ricerca delle foto. Quando ha raggiunto il numero di schede richiesto e terminato le ricerche, passa al lotto successivo anche se mancano ritratti o approvazioni. **Ferma e conserva le carte** mantiene schede, foto disponibili e approvazioni.

Le schede con foto richiedono sempre la verifica individuale del ritratto e dei diritti, anche scegliendo l’approvazione automatica o selettiva della coda. Le immagini restano fuori dalle richieste a ChatGPT. Il controllo dei nomi e degli alias aiuta a evitare doppioni. Verifica personalmente omonimie e pseudonimi.

### Ricerca delle foto per lotto

Il servizio consulta solo Wikipedia in italiano e inglese e Wikimedia Commons. Controlla i metadati di licenza, conserva i crediti e propone fino a cinque ritratti ordinati per qualità. Verifica sempre l’identità e i diritti sulla pagina originale.

Se manca un ritratto, il lotto passa al personaggio successivo. Usa **Solo senza foto** per trovare le schede da completare e **Carica una foto** per aggiungere un JPEG, PNG o WebP. Il filtro include anche le schede passate al caricamento manuale. **Mostra tutte le schede** ripristina la lista completa.

**Cerca altre foto** prova la pagina successiva. **Riprova dalla prima pagina** ricomincia la ricerca. Se non trova ritratti adatti conserva le precedenti proposte per lo stesso nome. Cambiare nome azzera le foto proposte.

Per i lotti in pausa, **Riprendi lotto** continua dalla coda salvata. Nei lotti in pausa, completati o parziali usa **Recupera le foto mancanti** per ripetere le ricerche concluse senza foto. Il server conserva le schede, le immagini già trovate e le approvazioni. Le schede passate esplicitamente al caricamento manuale restano tali.

Aggiorna insieme i servizi `game` e `faces`. Il servizio foto usa Python, OpenCV e YuNet. Non servono un browser sul server o credenziali per le immagini.

## Disponibilità delle fotografie

Le schede personali sono disponibili al loro proprietario. Quelle globali sono accessibili a tutti gli organizzatori. Può pubblicarle un gestore abilitato agli inviti, indicando fonte e licenza. La selezione durante la partita avviene sul server di gioco. Le foto restano fuori dalle richieste a ChatGPT.

Al primo aggiornamento il database collega ogni scheda alla foto corrispondente per identificativo, proprietario e ambito. Se esistono più foto compatibili, la scheda resta in attesa di una scelta esplicita. Apri **Schede approvate**, scegli il personaggio contrassegnato con **Senza foto** e usa **Aggiungi foto**. Le immagini storiche restano nel database. Disattivare la foto esclude la scheda sia dal Morphing sia dagli indizi. Per riabilitarla scegli **Attiva foto**.

## Regole della partita

Da **Regole delle prove pubbliche** imposta i valori predefiniti e, se serve, una regola specifica per Domande, Scova la parola, Morphing o musica. Le scelte si salvano con l’avvio della prova. Le prove di squadra mantengono le proprie regole.

| Impostazione | Intervallo | Nuova partita in regia |
| --- | --- | --- |
| Punti da sottrarre per errore | 0–10 | 1 |
| Riaperture da saltare | 0–10 | 1 |
| Fase finale | 0–60 secondi | 10 |
| Riammissione nel finale | Sì / No | Sì |

Lo zero disattiva ciascuna penalità separatamente. La mancata risposta entro il tempo della squadra segue la procedura di verifica di un errore. Ogni prenotazione blocca l’avanzamento e il tempo della prova, anche nel finale. Dopo un errore o una mancata risposta il server mostra l’esito per 1,5 secondi e riprende automaticamente dal fotogramma salvato. Le pause e le riconnessioni non consumano riaperture. Se tutte le squadre risulterebbero escluse rientra quella esclusa da più tempo.

Nel morphing i secondi finali si aggiungono ai 4–60 fotogrammi. Negli altri giochi pubblici occupano gli ultimi secondi della durata ordinaria, al massimo l’intera prova. L'ingresso in **Ultima possibilità** può riammettere tutte le squadre una volta sola. I punti persi restano tali. Un nuovo errore nel finale applica di nuovo le penalità. Il suono sulla TV è facoltativo. A tempo esaurito si passa alla fine della prova senza assegnare punti aggiuntivi.

## Esercizio e collaudo

La migrazione è automatica. Il normale backup PostgreSQL comprende i ritagli normalizzati e i metadati. Proteggi anche i backup. Il browser invia solo il ritaglio RGB di 480 × 480 senza metadati EXIF. Mille fotografie occupano circa 691 MB prima di compressione e indici. Conserva gli originali separatamente.

Il server usa cinque riferimenti indicati sul ritaglio, dieci punti di supporto stimati e otto ancoraggi fissi sul bordo. La forma cambia lungo tutta la sequenza. I colori cambiano più lentamente all’inizio e alla fine. Il primo e l’ultimo fotogramma mantengono i pixel dei ritagli. La preparazione è limitata a due sequenze concorrenti.

Per ogni sequenza tre thread dedicati calcolano e comprimono i fotogrammi in parallelo. Di norma il sistema operativo distribuisce il lavoro. I punti di controllo stimati restano nel ritaglio di 480 × 480 pixel.

Su Linux puoi vincolare i tre thread impostando `MOSCO_MORPH_CPUS` nel file `.env` di Compose e ricreando il servizio `game`. Verifica prima gli identificativi con `lscpu -e=CPU,SOCKET,CORE`. Inserisci tre numeri di CPU logiche separati da virgole, scegliendo tre coppie socket/core distinte. Entrambi i rendering simultanei usano lo stesso elenco, quindi lascialo vuoto per distribuire liberamente il carico. Se la configurazione è invalida, le CPU non sono consentite o la topologia non è verificabile, il servizio registra un avviso e usa la modalità automatica. Dopo una prova controlla `sudo docker compose logs --tail=200 game | grep 'Affinità verificata'` dalla directory di deploy. La voce `auto` indica un thread senza affinità verificata.

Il server salva i PNG in una tabella separata e consegna soltanto il fotogramma visibile. A fine prova elimina le immagini intermedie. La sequenza successiva sostituisce quella precedente. Il tempo di preparazione dipende dalle foto e dal processore.

I test automatici usano immagini sintetiche per verificare gli estremi pixel per pixel, la visibilità, i permessi, la prenotazione, le penalità, il finale e la selezione fra i soggetti disponibili. Per il collaudo dell’installazione verifica anche due ritratti autorizzati sulla TV fisica, la qualità delle transizioni e il tempo di preparazione con più partite attive.

### Conservazione, quote e diritti delle immagini

I nuovi ritratti sono memorizzati con compressione zlib senza perdita quando riduce la dimensione; quelli già presenti restano leggibili nel formato RGB originale. Limiti predefiniti: 300 ritratti e 128 MiB per proprietario, 3000 ritratti e 1024 MiB complessivi, configurabili con `MOSCO_PORTRAIT_MAX_OWNER`, `MOSCO_PORTRAIT_OWNER_MIB`, `MOSCO_PORTRAIT_MAX_TOTAL`, `MOSCO_PORTRAIT_TOTAL_MIB`. Le quote sono applicate anche all'approvazione dei lotti. I candidati temporanei hanno ulteriori limiti di 128 MiB per proprietario e 512 MiB globali. I fotogrammi e il resto del database occupano ulteriore spazio: monitorare il disco e prevedere margine per WAL e backup. Nessun ritratto già salvato viene eliminato per rientrare nella quota.

Prima di approvare una foto verificare la licenza, l'attribuzione, i diritti della persona ritratta e i vincoli sull'uso previsto. I ritagli e le trasformazioni da immagini CC BY-SA devono mantenere la licenza compatibile e indicare le modifiche, gli autori e le fonti. Le informazioni inserite in archivio vengono mostrate con la soluzione, non durante la prova; non equivalgono a una verifica legale automatica. Per foto globali non pubblicare immagini di cui non si dispone dei diritti.
