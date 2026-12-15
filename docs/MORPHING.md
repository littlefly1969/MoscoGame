# Morphing e regole delle prove pubbliche

## Prima prova con due immagini

1. Apri **Regia → Le mie risorse → Archivio volti e maschere**. Per materiale riservato a una partita apri **Dispositivi e regole** dalla partita.
2. Seleziona un’immagine di partenza e imposta **Maschera di partenza**. Centra il volto con lo zoom e il trascinamento. Posiziona i cinque punti su occhi, naso, centro della bocca e mento. Gli occhi sono ordinati come appaiono sullo schermo. Controlla il ritaglio, conferma i diritti e salva.
3. Ripeti per almeno un **Volto da indovinare**. Inserisci il nome, le risposte alternative e la difficoltà del personaggio. Volti frontali di dimensioni simili danno i risultati migliori. Una maschera può essere riutilizzata per più prove.
4. Scegli **Morphing → Fonte della prova → Volti**, quindi maschera, ambito e categoria. Con **Fai scegliere il volto a ChatGPT** autorizzi l’invio dei nomi e delle informazioni descrittive dei candidati. Per una prova interamente locale lascia la casella disattivata.
5. Con 30 fotogrammi e 10 secondi finali la prova dispone di 40 secondi di gioco effettivo. Il server prepara e registra la sequenza completa prima di avviare il timer. Il fotogramma iniziale occupa il primo secondo e il trentesimo mostra il risultato. Il volto rimane fermo per gli ulteriori 10 secondi.

Le figure illustrate, le figure geometriche create con ChatGPT e le sequenze PNG importate rimangono utilizzabili. Per queste sorgenti il motore distribuisce i fotogrammi già disponibili sui secondi selezionati. La sorgente **Volti** calcola ogni singolo passaggio dalle due immagini.

## Archivio e importazione

| Ambito | Chi carica | Dove si usa |
| --- | --- | --- |
| Globale | Gestore abilitato agli inviti, con fonte e licenza | Tutti gli organizzatori |
| Personale | Organizzatore | Le sue partite |
| Di partita | Proprietario della partita | Solo quella partita |

Maschere e ritratti si possono disattivare o eliminare. La modifica vale per le prove future. Una prova già avviata mantiene i fotogrammi necessari per sospensione e ripristino. Le immagini sono fornite dall’organizzatore. Nessun servizio esterno scarica fotografie. Il catalogo fotografico è inizialmente vuoto.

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

Con il [connettore personale aggiornato](../tools/plus/README.md) il piano ChatGPT valuta fino a 40 candidati, poi verifica la scelta. Al modello arrivano profilo, istruzioni, nomi, metadati di gioco e identificativi temporanei. Le immagini restano su MoscoGame. Con la riserva attiva, se il connettore è assente o la revisione fallisce, il server sceglie nello stesso elenco. Se nessuna foto soddisfa i filtri la regia può cambiarli prima di riprovare.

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

Il server usa una deformazione geometrica con cinque riferimenti mobili, otto ancoraggi del contorno e campionamento bilineare. Limita la preparazione a due sequenze concorrenti. Salva i PNG in una tabella separata e consegna soltanto il fotogramma visibile. A fine prova elimina le immagini intermedie. La sequenza successiva sostituisce quella precedente. Il tempo di preparazione dipende dalle foto e dal processore.

I test automatici usano immagini sintetiche per verificare gli estremi pixel per pixel, la visibilità, i permessi, la prenotazione, le penalità, il finale, la selezione simulata e la riserva. Per il collaudo dell’installazione verifica anche due ritratti autorizzati sulla TV fisica, la qualità delle transizioni e il tempo di preparazione con più partite attive.
