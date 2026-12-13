# Generare una carta con il proprio piano ChatGPT

Il programma genera una carta alla volta sul computer dell’organizzatore. Usa il flusso **Sign in with ChatGPT** per applicazioni open source eseguite localmente, disponibile per account Plus e Pro idonei. Servono il .NET SDK 10, un browser sullo stesso dispositivo e una connessione a OpenAI. La registrazione OAuth avviene nel browser e non richiede una chiave API. [Guida OpenAI per app open source](https://developers.openai.com/siwc/token-sharing-open-source)

## Generazione e importazione

Dalla radice del repository, esegui uno di questi comandi con un nome di file ancora libero.

```bash
dotnet run --project tools/plus -- quiz "Piccoli enigmi di logica" quiz.json
dotnet run --project tools/plus -- words "Animali del bosco" parole.json
dotnet run --project tools/plus -- draw "Oggetti della cucina" disegno.json
```

1. Nel browser scegli l’account e, alla prima registrazione, autorizza MoscoGame a usare il tuo piano ChatGPT.
2. Controlla il JSON salvato. Per importarlo, in MoscoGame apri **Catalogo carte → Importa JSON**, scegli il file o incolla il contenuto e premi **Importa carta**.

Dopo il nome del file puoi indicare un profilo locale (predefinito `personale`) e poi lo slug di un modello. Usa un profilo diverso per ogni account o workspace. Senza modello esplicito, il programma usa il primo modello visibile nell’elenco restituito per quell’account. Per rivedere il consenso di un profilo esistente aggiungi `--consent`. [Registrazione e accesso](https://developers.openai.com/siwc/token-sharing-open-source/sign-in) · [Modelli e inferenza](https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference)

## Uso del piano e credenziali

- Il programma invia a OpenAI il tema e il tipo di prova per creare la carta. Invia la bozza risultante in una seconda richiesta per la revisione automatica. Entrambe usano il piano autorizzato e impostano `store: false` sulla Responses API. Per il piano Plus il limite di cinque ore è condiviso con le altre app che usano il piano. [Gestisci l’uso in ChatGPT](https://chatgpt.com/settings/usage) · [Account e sessioni](https://developers.openai.com/siwc/token-sharing-open-source/profiles-and-sessions)
- Il profilo locale conserva il client ID emesso da OpenAI, l’identificativo verificato dell’account e, in un file separato, l’identificativo dell’installazione. I token restano in memoria durante il comando. All’uscita controllata il programma tenta di revocare la sessione rinnovabile. Per scollegare l’app o rivederne l’accesso, apri le impostazioni di ChatGPT. [Account e sessioni](https://developers.openai.com/siwc/token-sharing-open-source/profiles-and-sessions)
- Il flusso è in anteprima. La disponibilità dipende da account, workspace e politiche OpenAI. Se l’accesso o la quota impediscono la generazione, il comando termina senza produrre un file e senza passare a un altro metodo di fatturazione. La CLI supporta carte testuali per quiz, parole vietate e disegno. [Limiti dell’anteprima](https://developers.openai.com/siwc/token-sharing-open-source/preview-limitations) · [Errori e recupero](https://developers.openai.com/siwc/token-sharing-open-source/errors-and-recovery)

## Verifica locale

```bash
dotnet run --project tools/plus -- --self-test
```

Il test usa una callback su `127.0.0.1`, un servizio OpenAI simulato e una cartella temporanea. Verifica registrazione, PKCE, rifiuto di uno `state` errato, recupero da `invalid_grant`, controllo del consenso, revoca, completamento dello stream e validità del JSON per l’importazione. Usa soltanto credenziali simulate e lascia chiuso il browser.
