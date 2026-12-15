# Generare una carta con il proprio piano ChatGPT

Il programma genera una carta alla volta sul computer dell’organizzatore. Usa il flusso **Sign in with ChatGPT** per applicazioni open source eseguite localmente, disponibile per account Plus e Pro idonei. Servono il .NET SDK 10, un browser sullo stesso dispositivo e una connessione a OpenAI. La registrazione OAuth avviene nel browser e non richiede una chiave API. [Guida OpenAI per app open source](https://developers.openai.com/siwc/token-sharing-open-source)

## Licenza e autonomia

Questo programma in `tools/plus` rimane sotto [GNU GPL versione 3](LICENSE). Si può copiare la sola cartella, entrare nella copia ed eseguire `dotnet run -- --self-test` con SDK .NET 10. Il comando di generazione su file funziona indipendentemente dal server MoscoGame. I file in `Contracts` adattano al programma autonomo le sole regole per i dati delle carte della [versione GPL](https://github.com/littlefly1969/MoscoGame/tree/7412e6ea0570818f39810373f409680c1b17a0c6). Il 15 dicembre 2026 la validazione e il collaudo sono stati separati dai progetti del gioco.

La disponibilità del piano dipende dalle condizioni e dall'abilitazione di OpenAI. La licenza del connettore non garantisce l'idoneità di un servizio remoto o commerciale. Verificala prima di usare questa modalità con la regia. Le API a consumo sono una configurazione separata.

## Collegare il proprio piano alla regia

1. Apri **Regia → Le mie risorse → ChatGPT personale → Collega ChatGPT**. Conserva il codice di 43 caratteri in un gestore di password personale. La regia lo mostra una volta sola.
2. Sul computer dove usi ChatGPT, apri un terminale nella radice di MoscoGame e avvia il comando mostrato in regia. Sostituisci il dominio dell’esempio con l’origine HTTPS del tuo server.

   ```bash
   dotnet run --project tools/plus -- connect https://gioco.example.org
   ```

3. Incolla il codice quando richiesto. Verifica dominio e nome dell’organizzatore, digita `SI` e autorizza il profilo nel browser. Avvia il connettore solo per una regia di tua fiducia, perché potrà inviare richieste che consumano il tuo piano. I parametri opzionali dopo il dominio sono il profilo locale, il modello e `--consent`.
4. Lascia aperto il terminale. In regia premi **Controlla stato** e seleziona **ChatGPT personale** quando vuoi generare una carta. Puoi sempre giocare con il catalogo. Il connettore accetta una richiesta alla volta e invia la carta dopo la revisione. Il server scarta le risposte tardive o non valide. Dopo 50 secondi la richiesta scade, senza passaggio automatico alle API a pagamento.
5. Con **Ctrl+C** interrompi il servizio locale. Al riavvio usa lo stesso codice e autorizza di nuovo il profilo. Il codice di collegamento resta valido per le tue partite fino a **Revoca collegamento** o **Rigenera codice**. La revoca annulla anche la consegna di una carta in corso. Le richieste già inviate a OpenAI possono comunque consumare quota.

Il server memorizza l’impronta del codice MoscoGame. Il computer dell’organizzatore mantiene i token OAuth in memoria e li rinnova durante l’uso. Solo i parametri della prova e la carta vengono scambiati con il server di gioco. Proteggi anche la rete tra eventuali proxy interni perché il codice è un segreto di accesso.

## Generazione e importazione

Dalla radice del repository, esegui uno di questi comandi con un nome di file ancora libero.

```bash
dotnet run --project tools/plus -- quiz "Piccoli enigmi di logica" quiz.json
dotnet run --project tools/plus -- words "Animali del bosco" parole.json
dotnet run --project tools/plus -- draw "Oggetti della cucina" disegno.json
dotnet run --project tools/plus -- lips "Frasi buffe in famiglia" labbra.json
dotnet run --project tools/plus -- discover "In vacanza al mare" scova.json
```

1. Nel browser scegli l’account e, alla prima registrazione, autorizza MoscoGame a usare il tuo piano ChatGPT.
2. Controlla il JSON salvato. Per importarlo, in MoscoGame apri **Catalogo carte → Importa JSON**, scegli il file o incolla il contenuto e premi **Importa carta**.

Per **Lettura delle labbra** la frase segreta va in `answer` (da una a sei parole, massimo 48 caratteri), con `prompt` vuoto. Per **Scova la parola** usa un indizio di massimo 60 caratteri in `prompt`. La soluzione in `answer` contiene un’unica frase di 3–9 parole, ciascuna da 1 a 12 caratteri, per un massimo di 55 caratteri inclusi gli spazi. Lascia `variants` vuoto e controlla gli accenti prima di importare la carta.

Dopo il nome del file puoi indicare un profilo locale (predefinito `personale`) e poi lo slug di un modello. Usa un profilo diverso per ogni account o workspace. Senza modello esplicito, il programma usa il primo modello visibile nell’elenco restituito per quell’account. Per rivedere il consenso di un profilo esistente aggiungi `--consent`. [Registrazione e accesso](https://developers.openai.com/siwc/token-sharing-open-source/sign-in) · [Modelli e inferenza](https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference)

## Uso del piano e credenziali

- Il programma invia a OpenAI il tema e il tipo di prova per creare la carta. Invia la bozza risultante in una seconda richiesta per la revisione automatica. Entrambe usano il piano autorizzato e impostano `store: false` sulla Responses API. Per il piano Plus il limite di cinque ore è condiviso con le altre app che usano il piano. [Gestisci l’uso in ChatGPT](https://chatgpt.com/settings/usage) · [Account e sessioni](https://developers.openai.com/siwc/token-sharing-open-source/profiles-and-sessions)
- Il profilo locale conserva il client ID emesso da OpenAI, l’identificativo verificato dell’account e, in un file separato, l’identificativo dell’installazione. I token restano in memoria durante il comando. All’uscita controllata il programma tenta di revocare la sessione rinnovabile. Per scollegare l’app o rivederne l’accesso, apri le impostazioni di ChatGPT. [Account e sessioni](https://developers.openai.com/siwc/token-sharing-open-source/profiles-and-sessions)
- Il flusso è in anteprima. La disponibilità dipende da account, workspace e politiche OpenAI. Se l’accesso o la quota impediscono la generazione, il comando termina senza produrre un file e senza passare a un altro metodo di fatturazione. La CLI supporta carte testuali per quiz, parole vietate, disegno, lettura delle labbra e Scova la parola. [Limiti dell’anteprima](https://developers.openai.com/siwc/token-sharing-open-source/preview-limitations) · [Errori e recupero](https://developers.openai.com/siwc/token-sharing-open-source/errors-and-recovery)

## Verifica locale

```bash
dotnet run --project tools/plus -- --self-test
```

Il test usa una callback su `127.0.0.1`, un servizio OpenAI simulato e una cartella temporanea. Verifica registrazione, PKCE, rifiuto di uno `state` errato, recupero da `invalid_grant`, controllo del consenso, rinnovo, rotazione del token e revoca, completamento dello stream e validità del JSON per l’importazione. Usa soltanto credenziali simulate e lascia chiuso il browser.
