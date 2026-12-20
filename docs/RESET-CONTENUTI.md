# Pulizia dei contenuti sul server 180

Operazione **manuale, globale e distruttiva per tutti gli account**. L'avvio e l'aggiornamento non la eseguono. Usare dalla radice dell'installazione esistente, con Docker locale. Prima verificare il server, la directory e l'identificativo del database.

## Cosa cambia

- Si cancellano carte generate e importate, canzoni dell'archivio, disegni, persone, bozze, foto e fotogrammi, mazzi, lotti, coda e piani di generazione, dati di utilizzo, statistiche e tutte le partite, anche sospese o di laboratorio. Le immagini caricate risiedono in PostgreSQL.
- Restano account, permessi, sessioni di login, inviti, preferenze, collegamenti ChatGPT, registrazioni ESP32, TV, lettori musicali ed Echo/Alexa, credenziali, abbinamenti vocali e cataloghi configurati sui dispositivi. Le tracce del lettore restano disponibili. Non si modificano file di configurazione, certificati, volumi dei connettori o file locali dei dispositivi.
- Scadono con le partite i codici e le sessioni temporanee di stanza. I dispositivi permanenti vengono liberati dalla stanza cancellata e possono essere assegnati alla prossima partita senza registrarli di nuovo.

## Procedura

1. Eseguire l'inventario in sola lettura. I numeri indicano le righe per tabella. Verificare che siano quelli attesi.

   ```bash
   bash deploy/reset-content.sh
   ```

2. Avvisare i giocatori. Preparare una directory privata di proprietà dell'operatore, su spazio protetto con capacità sufficiente per un dump completo. Verificare prima la procedura di ripristino su un'istanza separata. Fermare solo il gioco, che contiene anche i processi di generazione.

   ```bash
   mkdir -p -m 700 "$HOME/mosco-backup"
   docker compose -f deploy/compose.yaml stop game
   bash deploy/reset-content.sh
   ```

3. Solo dopo aver confermato il risultato dell'anteprima, eseguire il comando seguente. Lo script crea un dump privato con nome univoco e controlla che sia leggibile da `pg_restore`. Questa verifica non sostituisce una prova di ripristino. Conservare il percorso stampato e proteggere il dump, che contiene dati personali, foto e credenziali.

   ```bash
   bash deploy/reset-content.sh --apply CANCELLA-CONTENUTI "$HOME/mosco-backup"
   ```

4. Attendere la conferma di completamento. Ripetere l'inventario e verificare che tutti i conteggi siano zero. Riavviare solo il gioco e verificare da un account esistente che archivi e coda siano vuoti e che i dispositivi risultino ancora registrati.

   ```bash
   bash deploy/reset-content.sh
   docker compose -f deploy/compose.yaml start game
   docker compose -f deploy/compose.yaml ps
   ```

## In caso di errore

Un backup assente o illeggibile interrompe l'operazione prima della cancellazione. PostgreSQL esegue la pulizia in una transazione. Se il server è attivo, lo schema è inatteso, restano contenuti o cambia una configurazione protetta, la procedura si interrompe senza confermare le cancellazioni. Un file `backup.partial` non è un backup verificato. Se la connessione si interrompe durante la conferma, rieseguire l'anteprima per accertare lo stato prima di decidere come procedere.

Lo script riconosce le tabelle dello schema v7 e le nuove tabelle di coda, pianificazione e statistiche quando presenti. Con altre tabelle in `public` si ferma per consentire il controllo delle dipendenze. Non rimuovere i volumi. Per recuperare dati dopo una pulizia confermata, ripristinare il dump in un database separato e controllarlo prima di intervenire sul server. La pulizia logica lascia intatti i backup e segue i normali tempi di recupero dello spazio di PostgreSQL.
