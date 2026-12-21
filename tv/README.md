# MoscoGame TV

L'APK apre a schermo intero la stessa pagina React `/tv` disponibile nel browser. In entrambi i casi, scegli **Mostra codice TV** e conferma dalla regia entro tre minuti.

- **Le mie risorse → Le mie TV → Salva TV** registra lo schermo per l'organizzatore. Apri **Dispositivi e regole → Le mie TV** nella partita e scegli **Assegna TV**. Se salvi la TV da qui, viene già assegnata. **Rimuovi dalla partita** libera lo schermo senza revocare la registrazione. A partita conclusa resta visibile la classifica fino alla rimozione o alla successiva assegnazione. **Revoca TV** richiede una nuova registrazione.
- **Dispositivi e regole → Associazione TV temporanea** offre una sessione di 12 ore per una sola stanza, utile su uno schermo preso in prestito.

## Schermo e suoni

In alto trovi lo schermo intero, se disponibile nel browser, i suoni e il comando per scollegare o revocare la TV. Attiva **Suoni TV** con il telecomando. Durante la prova e la risposta sentirai un bip al secondo negli ultimi cinque secondi e un tono più lungo allo zero. La scelta vale per la pagina aperta e si azzera alla ricarica.

L'app Fire TV tiene acceso lo schermo in primo piano. Nel browser, la TV associata richiede il blocco dello standby e lo rinnova quando torni sulla pagina. Se compare **Evita standby**, premilo per riprovare. Se compare **Standby gestito dal dispositivo**, il browser non offre questa funzione. Le impostazioni di alimentazione del dispositivo possono comunque interrompere la sessione.

Le TV hanno accesso in sola lettura. Il codice iniziale è monouso. La credenziale permanente rimane valida sul server fino alla revoca. Il cookie sul dispositivo si rinnova durante l'uso per 365 giorni. Dopo un lungo periodo di inattività o la cancellazione dei dati locali, revoca la vecchia risorsa e ripeti il collegamento.

L'SDK minimo è Android API 26. I modelli Android TV e Fire TV con Fire OS 7 o successivo sono candidati al collaudo, previa verifica del modello, della versione del sistema operativo e del WebView. Fire OS 5 e 6 hanno un livello SDK inferiore. Vega OS usa un formato applicativo diverso. L'APK non richiede Google Play Services.

## Fire TV Stick via Internet

Per Fire OS 7 e 8 con installazione da fonti esterne disponibile. Controlla **Impostazioni → La mia Fire TV → Informazioni**. Vega OS richiede un altro formato e Fire OS 5 e 6 sono sotto il requisito minimo. Per usare solo il browser, dove disponibile, apri [la modalità TV](https://moscogame.littlefly.it/tv) e salvala tra i preferiti.

1. Dopo il rilascio del server, installa **Downloader by AFTVnews** dallo store della Fire TV. In **La mia Fire TV → Opzioni sviluppatore → Installa app sconosciute**, abilita Downloader. Se le opzioni sono nascoste, in **Informazioni** premi sette volte il tasto centrale sul nome della Fire TV e torna indietro. Lascia disattivato il debug ADB.
2. In Downloader digita **https://moscogame.littlefly.it/tv.apk**, poi scegli **Installa → Apri**. A questo punto puoi togliere il permesso a Downloader.
3. Premi **Mostra codice TV**, poi **Le mie risorse → Le mie TV → Salva TV** nella regia. Usa la registrazione permanente per riutilizzare lo schermo in altre partite.
4. Per le novità del gioco riapri la TV o premi **☰ → Ricarica la TV**. Per l’app, fuori partita, premi **☰ → Aggiorna o reinstalla**. Se c’è una versione nuova appare **Aggiorna**, altrimenti **Reinstalla**. Abilita MoscoGame TV come sorgente quando richiesto e conferma l’operazione di sistema. Se necessario, torna nel menu e ripeti. Si può revocare il permesso alla fine.
5. Se l’app non si apre più, riscarica lo stesso indirizzo con Downloader e installa sopra la versione esistente. Disinstallare l’app o cancellarne i dati elimina l’abbinamento locale.

La build di produzione incorpora il dominio indicato nel workflow. Il server pubblica solo sul dominio configurato. La chiave viene creata al primo avvio nel volume Docker dedicato `tv-key`. Conservalo anche quando sposti il server. Il servizio di firma opera senza rete, il gioco legge solo il volume di distribuzione. L’app scarica esclusivamente da due percorsi HTTPS fissi, verifica integrità, identificativo, versione e certificato. Un ritorno a una versione precedente viene rifiutato. La pagina web non può avviare l’installazione.

## Compilazione

Servono un JDK 17 completo, Gradle 8.9, Android SDK Platform 35 e Build Tools 34.0.0. I plugin del progetto sono AGP 8.7.3 e Kotlin 2.0.21. Android Studio può usare la stessa installazione del SDK. Per l'installazione di prova aggiungere Android SDK Platform Tools (`adb`).

Eseguire i comandi dalla radice del repository. Sostituire il dominio di esempio con quello HTTPS dell'installazione, servito con una catena TLS riconosciuta dal dispositivo. Si può impostare anche la proprietà Gradle `-PmoscoGameTvOrigin=https://game.example.org`, che ha precedenza sulla variabile d'ambiente. L'origine è obbligatoria e viene incorporata nell'APK. Include lo schema HTTPS, il nome host e l'eventuale porta.

```sh
export ANDROID_HOME=/percorso/android-sdk
export MOSCOGAME_TV_ORIGIN=https://game.example.org
gradle -p tv :app:testDebugUnitTest :app:lintDebug :app:assembleDebug
adb install -r tv/app/build/outputs/apk/debug/app-debug.apk
adb shell am start -n io.github.littlefly1969.moscogame.tv/.TvActivity
```

Il server o proxy pubblica `/tv`, file statici, media, API e SignalR sotto la stessa origine HTTPS. La pagina TV deve escludere frame, service worker e contenuti di terze parti tramite la Content Security Policy. Limitare `connect-src` all'origine HTTPS e all'indirizzo WSS corrispondente. L'origine e la pagina TV devono servire le richieste senza reindirizzamenti esterni. Servire sessione e dati di gioco con `Cache-Control: no-store`. L'autorizzazione rimane applicata dal backend a ogni operazione, anche su SignalR.

L'APK apre solo la pagina principale `/tv`, limita le richieste HTTPS intercettabili all'origine compilata, cancella le richieste con errori di certificato e disattiva cookie di terze parti, accesso ai file, debug WebView e richieste di rete da service worker. La sessione vive nel cookie `HttpOnly`, `Secure` e `SameSite=Strict` rilasciato dal backend. Il codice di associazione e il segreto temporaneo restano nella vista durante il pairing. Le restrizioni del server e della pagina coprono anche WebSocket e richieste che WebView non intercetta.

## Collaudo

I test JVM verificano la pagina iniziale, il controllo dell'origine, i percorsi esclusi e il trattamento delle porte. Per ogni prova su hardware annotare modello, versione OS, versione WebView, esito e data.

1. Installare su un Android TV e su una Fire TV con Fire OS. Aprire MoscoGame TV dal launcher con il telecomando. Verificare che il D-pad renda il focus visibile, che il tasto centrale attivi i controlli e che Indietro riporti al launcher.
2. Associare la TV dalla regia. Verificare la stessa partita sui due schermi, compresi punteggi e timer. Provare un codice scaduto, il riuso di un codice e una stanza diversa da quella associata. Verificare che la TV acceda solo alla vista pubblica della stanza autorizzata.
3. Premere Home, avanzare la partita dalla regia e riaprire l'app. La WebView riparte con la sessione salvata e mostra lo stato aggiornato. Ripetere dopo avere chiuso l'app, sospeso e ripreso una partita. Dopo una scadenza della sessione verificare la richiesta di una nuova associazione.
4. Interrompere e ripristinare il Wi-Fi sia a vista caricata sia prima dell'avvio. Verificare la riconnessione di React nel primo caso. Nel secondo verificare il focus su **Riprova** e il ripristino con il tasto centrale. Su staging verificare che una configurazione TLS non valida mostri un errore senza consentire di procedere.
5. Se la partita contiene media, verificare riproduzione, proporzioni, avanzamento, arresto durante la sospensione e riallineamento alla riapertura. Per l'audio, l'avvio richiede un gesto esplicito, per esempio il tasto centrale su un controllo di riproduzione.

## Firma e aggiornamenti

Per una nuova versione incrementare `moscoGameTvVersionCode` e impostare `moscoGameTvVersionName`. Usare un keystore di rilascio conservato fuori dal repository. Il primo comando di firma per un'app nuova usa una chiave dedicata, che si può creare con `keytool -genkeypair -keystore /percorso/moscogame-tv.jks -alias moscogame-tv -keyalg RSA -keysize 3072 -validity 10000`. Il programma richiede le password in modo interattivo.

```sh
gradle -p tv -PmoscoGameTvVersionCode=2 -PmoscoGameTvVersionName=0.1.1 :app:lintRelease :app:assembleRelease
android_build_tools="$ANDROID_HOME/build-tools/34.0.0"
unsigned_apk=tv/app/build/outputs/apk/release/app-release-unsigned.apk
aligned_apk=tv/app/build/outputs/apk/release/app-release-aligned.apk
signed_apk=tv/app/build/outputs/apk/release/MoscoGame-TV.apk

"$android_build_tools/zipalign" -f -v 4 "$unsigned_apk" "$aligned_apk"
"$android_build_tools/apksigner" sign --ks /percorso/moscogame-tv.jks \
  --ks-key-alias moscogame-tv --out "$signed_apk" "$aligned_apk"
"$android_build_tools/apksigner" verify --verbose --print-certs "$signed_apk"
adb install -r "$signed_apk"
```

Per aggiornare un'installazione, usare lo stesso identificativo e certificato di firma e un codice versione più alto. Provare l'aggiornamento su entrambi i dispositivi prima della distribuzione. L'installazione diretta si abilita secondo le impostazioni del dispositivo. Per un eventuale rilascio negli store, verificare i requisiti del canale scelto.

[Android TV, configurazione e launcher](https://developer.android.com/training/tv/get-started/create) · [Android Gradle Plugin 8.7](https://developer.android.com/build/releases/agp-8-7-0-release-notes) · [Amazon, versioni di Fire OS](https://developer.amazon.com/docs/fire-tv/fire-os-overview)

## CA dedicata per una LAN di prova

L'APK standard usa solo le autorità di sistema. Una CA aggiunta dall'utente sul telefono o sulla TV non è sufficiente. Per un server con certificato privato, dalla radice eseguire `bash scripts/prepare-tv-ca.sh /percorso/ca.pem` e poi la compilazione debug indicata sopra. Usare il certificato pubblico della CA dedicata. L'APK debug risultante si fida esclusivamente di quella CA, continua a verificare il nome HTTPS e mantiene il blocco del traffico in chiaro. La configurazione release resta invariata.

Per tornare alle CA di sistema togliere i due file locali generati `tv/app/src/debug/res/raw/mosco_ca.pem` e `tv/app/src/debug/res/xml/network_security_config.xml` e ricompilare. La build manuale su GitHub usa il profilo standard.
