# Motore delle prove e nuove carte

Tre modalità condivise: prenotazione (telefono ufficiale o ESP32), prova di squadra con esecutore separato, risposta simultanea.
Il server conserva timer, prenotazioni, sequenza di rivelazione, punteggi, risposte simultanee e ordine delle opzioni.
Il browser TV (/tv, inclusi Fire TV / Silk) usa esclusivamente la proiezione autorizzata. I nuovi giochi non richiedono Alexa.

| Prova | Durata iniziale | Fonte in partita | Regola |
|---|---:|---|---|
| Ghigliottina | 60 s | Mazzo o AI dinamica | 5 indizi, prenotazione, punteggi e penalità pubbliche |
| Mimo | 60 s | Mazzo o AI dinamica | Soggetto privato, risposta a voce, +3. Due presenti per squadra con formazione definita |
| Indovina chi sono | 50 s | Mazzo, AI dinamica o schede canzoni | 5 indizi. Il punteggio è 6 meno il numero di indizi visibili alla prenotazione |
| Metti in ordine | 45 s | Mazzo o AI dinamica | Una permutazione per ufficiale. +3 per ogni ordine esatto, nessun vantaggio di velocità |

Le risposte simultanee della medesima finestra possono arrivare con revisioni diverse: il lock PostgreSQL serializza
le operazioni e il server accetta una sola consegna per squadra, esclusivamente nella finestra attiva.
Prima della chiusura non vengono trasmessi né risposte né punteggi parziali, solo il totale delle consegne e il proprio stato.
La chiusura avviene a scadenza o con tutte le risposte; ripristino e sospensione non cambiano l'ordine iniziale.

In **Carte e archivi** (`/archivi`) prepara i lotti in **Generazione**, controlla le bozze in **Revisione** e organizza le carte in **Gestione mazzi**. Ogni gioco parte con l'archivio vuoto. Puoi importare le tue carte da **Importa ed esporta → Importa JSON**.

In regia scegli la fonte per ciascuna prova. **Scegli mazzi** limita la pesca alle raccolte selezionate. Con **AI dinamica · ChatGPT** indica tema, difficoltà e istruzioni. Il modello prepara e verifica la carta prima dell'avvio. Se la fonte manca o fallisce il tabellone si blocca sulla prova prevista. Risolvi la causa e premi **Riprova**.

### Campi per l'importazione

- `guillotine` e `person` richiedono cinque indizi in `items`, la soluzione in `answer` e la spiegazione in `explanation`.
- `order` richiede il criterio in `prompt` e quattro etichette in `items`, nell'ordine corretto. La risposta unisce le etichette con ` → `. Se ometti `answer` il server la ricava. Indica in `explanation` i dati che dimostrano l'ordine.
- Per `mime` usa lo stesso soggetto in `prompt` e `answer`.

I controlli comprendono i test del motore e delle carte, l’integrazione HTTP, il connettore simulato e Playwright.
Un collaudo con ESP32 fisico, Amazon Silk e account ChatGPT reale rimane necessario prima del rilascio operativo.

## Archivio personaggi condiviso
In **Indovina chi sono** la fonte **Mazzo** riunisce carte testuali a cinque indizi e schede approvate di **Personaggi**. Per usare solo queste ultime, scegli il loro mazzo. Sono ammesse le schede personali dell'organizzatore o condivise, con ritratto attivo. I partecipanti vedono gli indizi già svelati. Le correzioni valgono per i turni successivi.

Con **AI dinamica · ChatGPT** il sistema genera una carta testuale per la prova imminente. Con **Canzoni dagli indizi · senza audio** usa le [schede musicali approvate](PROVA_MUSICALE.md). Se la fonte selezionata è esaurita o indisponibile, il server attende un intervento senza passare a un'altra fonte.
