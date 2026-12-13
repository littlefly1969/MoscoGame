# Organizzazione dello sviluppo

Nota storica del 13 dicembre 2026. La scelta dei modelli riguarda il lavoro sul repository e può cambiare senza effetti sulla partita o sulle API.

## Strategia proposta per modelli e agenti

**Raccomandazione al 13 dicembre 2026:** un coordinatore unico sul repository, con GPT-6.3 Astra per architettura, integrazione e revisione dei rischi; GPT-6.2 Sol per attività di codice circoscritte. Le guide ufficiali distinguono l'uso quotidiano di Sol dai cambiamenti complessi di Astra. La scelta concreta dipende dai modelli e dalle quote disponibili nel client.

| Responsabilità | Modello proposto | Perimetro |
| --- | --- | --- |
| Coordinamento | GPT-6.3 Astra | Piano, contratti, priorità, integrazione e accettazione |
| Backend | GPT-6.2 Sol | Parti assegnate di .NET/PostgreSQL e test relativi |
| Frontend / APK | GPT-6.2 Sol | React e contenitore TV, con contratti condivisi |
| Firmware | GPT-6.2 Sol; revisione Astra dove serve | ESP-IDF, protocollo e prove di temporizzazione |
| Revisione critica | GPT-6.3 Astra su compiti mirati | Autorizzazioni, concorrenza, ripristino e sicurezza |

Lo sviluppo iniziale è stato suddiviso fra motore, web, carte, TV, firmware e test. Il coordinatore ha curato API, persistenza, integrazione e revisione. Il repository resta la fonte comune. Si può scegliere il coordinatore dal selettore del client quando il modello è disponibile.

## Controllo del lavoro e dei token

Proposta: al massimo 2–3 agenti operativi contemporanei su parti indipendenti. Un contratto condiviso viene stabilizzato prima che backend, UI e firmware lo implementino. Ogni attività ha obiettivo, file assegnati, dipendenze, criteri di completamento e verifiche. Si usano branch/worktree o ownership dei file per evitare scritture concorrenti.

Il coordinatore integra i risultati e verifica ogni incremento end-to-end. Nessun agente considera completato il proprio pezzo se il comportamento non si integra nella partita. Revisioni mirate sono separate dalla stesura iniziale.

Più agenti possono consumare più token; il beneficio va misurato, non dato per certo [S20]. Si conserva un breve stato di avanzamento nel repository, si fornisce a ciascun agente solo il contesto pertinente e si limita l'output dei log. Ragionamento più intenso per rischi reali, non per ogni modifica.

Si registrano consumo e problemi risolti per fase; budget e limite di parallelismo si adattano sulla base dei primi incrementi. Non si promettono percentuali di risparmio o consegna completa con un solo prompt.

Riferimenti di processo nella [sezione 22 del progetto](PROGETTO_MOSCOGAME.md), voci S19 e S20.
