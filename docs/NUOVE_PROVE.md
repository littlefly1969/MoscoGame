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


## Zoom fotografico
Da **Catalogo carte → Foto per Zoom** cerca un soggetto su Wikipedia in italiano e inglese e su Wikimedia Commons oppure carica un JPEG/PNG di cui hai i diritti.
I risultati delle voci sono contrassegnati con **Wikipedia IT** o **Wikipedia EN**. Le immagini comuni alle due edizioni o alla ricerca diretta compaiono una volta sola. Premi **Visualizza fotografia** per aprire il file verificato su Commons.
Da una carta Zoom generata da ChatGPT puoi anche avviare la ricerca con il soggetto già compilato. La ricerca è esplicita,
non trasmette dati della partita. Il server accetta solo termini testuali o ID numerici, non URL arbitrari; risolve le foto
tramite API Commons e accetta solo JPEG/PNG con licenze selezionate e attribuzione. Nessun redirect o cookie, limiti su
dimensioni, byte, frequenza, concorrenza e tempo di richiesta. La disponibilità del provider non è necessaria per giocare.

L'organizzatore sceglie la fotografia, il punto di partenza e la soluzione, controlla otto ritagli PNG, quindi approva e salva.
La preparazione avviene nel browser, senza conservare sul server l'originale: solo la sequenza validata e i crediti.
Il server non invia titolo, autore o pagina Commons durante la prova, ma li mostra insieme alla soluzione alla chiusura.
Il gioco resta utilizzabile con le illustrazioni AI e il catalogo locale anche senza fotografie o collegamento Internet.
Verifica pertinenza, diritti e attribuzione prima di approvare; per immagini CC BY-SA i ritagli mantengono la stessa licenza.

## Archivio personaggi condiviso
Indovina chi sono può usare le schede già approvate del modulo Personaggi (PR #14): la regia seleziona Archivio personaggi approvati, tema, difficoltà e fallback. Il server considera soltanto schede private del proprietario o globali, con ritratto attivo, e non mostra bozze, nomi, biografie o indizi futuri. Le schede incompatibili sono saltate. Se esaurito e autorizzato, usa il catalogo di base. Anche il fallback di ChatGPT privilegia l’archivio approvato. Le correzioni valgono per i turni successivi, non alterano una prova già iniziata.
