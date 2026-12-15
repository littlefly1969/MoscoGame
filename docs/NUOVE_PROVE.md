# Motore delle prove e nuove carte

Tre modalità condivise: prenotazione (telefono ufficiale o ESP32), prova di squadra con esecutore separato, risposta simultanea.
Il server conserva timer, prenotazioni, sequenza di rivelazione, punteggi, risposte simultanee e ordine delle opzioni.
Il browser TV (/tv, inclusi Fire TV / Silk) usa esclusivamente la proiezione autorizzata. I nuovi giochi non richiedono Alexa.

| Prova | Durata iniziale | Carte di riserva | Regola |
|---|---:|---:|---|
| Ghigliottina | 60 s | 12 | 5 indizi, prenotazione, punteggi e penalità pubbliche |
| Zoom | 30 s | 10 | 10 PNG realmente ritagliati; uno solo arriva al client |
| Mimo | 60 s | 24 | 2 persone minime nella squadra di turno, soggetto privato, +3 |
| Indovina chi sono | 50 s | 12 | 5 indizi; 6 meno il numero di indizi visibili al momento del buzz |
| Metti in ordine | 45 s | 12 | una permutazione per ufficiale; +3 per ogni ordine esatto, nessun vantaggio di velocità |

Le risposte simultanee della medesima finestra possono arrivare con revisioni diverse: il lock PostgreSQL serializza
le operazioni e il server accetta una sola consegna per squadra, esclusivamente nella finestra attiva.
Prima della chiusura non vengono trasmessi né risposte né punteggi parziali, solo il totale delle consegne e il proprio stato.
La chiusura avviene a scadenza o con tutte le risposte; ripristino e sospensione non cambiano l'ordine iniziale.

Regia: selezione per modalità, tempi, penalità per prove a prenotazione, fonte (catalogo/ChatGPT/carta importata),
anteprima, approvazione e istruzioni per gioco. La generazione personale mantiene i due passaggi di revisione,
con riserva PostgreSQL se abilitata. Zoom AI produce forme geometriche originali e il server le rasterizza;
non effettua scraping di immagini. È possibile importare sequenze PNG validate.

Per importare: game = guillotine/person/order/mime/zoom; items contiene 5 indizi per guillotine/person o
4 etichette in ordine corretto per order; answer per order = etichette unite da " → " (anche ricavabile se omesso
in import manuale); explanation dimostra le associazioni o l'ordine. Per mime prompt = answer.
Per zoom usa 4–12 PNG statici (max 48 KiB per fotogramma, max 1024×1024); prompt fisso. Non incorporare testo della soluzione
in immagini o metadati. I dati dei giocatori non vengono inviati al generatore.

Controlli: test Core, Cards, integrazione HTTP, connettore simulato, Playwright e pipeline esistente.
Un collaudo con ESP32 fisico, Amazon Silk e account ChatGPT reale rimane necessario prima del rilascio operativo.
