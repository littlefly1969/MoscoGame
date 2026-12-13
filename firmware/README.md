# Pulsante MoscoGame per ESP32

Prototipo ESP-IDF 5.5.x per un pulsante e un buzzer. La scheda interroga MoscoGame tramite HTTPS su Wi-Fi. Il server comunica la modalità e assegna le prenotazioni nell’ordine osservato dal server. GPIO, polarità, debounce, tipo di buzzer e intervalli si impostano in `idf.py menuconfig`, nel menu **MoscoGame**.

## Banco e compilazione

Usare una scheda di sviluppo con Wi-Fi, il relativo schema dei pin e l’alimentazione USB della scheda durante le prove. Il target di compilazione iniziale è `esp32`. Per una famiglia differente, impostare il target ESP-IDF corrispondente e verificare GPIO, pin riservati, piedinatura e dimensione della flash prima di collegare i componenti.

| Componente | Profilo iniziale per ESP32 classico |
| --- | --- |
| Pulsante | Pulsante momentaneo tra GPIO23 e GND, attivo basso con pull-up interno. |
| Buzzer | GPIO18 come segnale verso il circuito di pilotaggio, attivo alto. Per un buzzer passivo selezionare la modalità PWM. |
| Alimentazione | Scheda di sviluppo via USB e massa in comune con il circuito di pilotaggio. Dimensionare il pilotaggio dai dati del buzzer e dal limite del GPIO della scheda. |

Il valore iniziale di debounce è 20 ms. L’interrupt accoda livello e timestamp monotono. La task del pulsante richiede stabilità in entrambi i sensi e usa l’istante dell’ultimo fronte che si è stabilizzato. Tenere premuto genera una sola pressione. Una pressione già presente all’avvio è ignorata fino al rilascio. Rete e suoni procedono su task proprie. I collegamenti e la sezione di alimentazione per batteria, ricarica e protezione si definiscono quando sarà selezionata la scheda. [Riferimento GPIO Espressif](https://docs.espressif.com/projects/esp-idf/en/v5.5/esp32/api-reference/peripherals/gpio.html)

Attivare l’ambiente ESP-IDF e compilare dalla radice del repository.

```sh
cd firmware
idf.py set-target esp32
idf.py build
```

Il progetto usa la tabella partizioni in `partitions.csv`. Il firmware e le impostazioni del singolo modulo sono scritti separatamente. [Installazione ESP-IDF](https://docs.espressif.com/projects/esp-idf/en/v5.5/esp32/get-started/index.html)

## Associazione e flash

In **Dispositivi e regole** il proprietario sceglie un nome e preme **Registra pulsante**. `POST /api/controllers` accetta `{"name":"Rosso"}` e restituisce ID e token una sola volta. Il token è personale della scheda e rimane valido fino alla revoca. Il server conserva solo il digest. Prima di chiudere il pannello copia il token e custodiscilo come una password. Per il prototipo si scrive il token nella partizione NVS `mosco_cfg` della scheda, insieme alla configurazione Wi-Fi. Il nome `label` distingue le schede nelle misure. Usare soltanto lettere ASCII, cifre, trattini e trattini bassi per quel nome. Usare una rete WPA2/WPA3 PSK e un URL HTTPS del backend con nome coerente con il suo certificato, senza barra finale. Il firmware verifica la catena tramite il bundle CA di ESP-IDF, il nome del server e le date del certificato. Sincronizza l’orologio via SNTP prima della prima richiesta. Per una rete di laboratorio isolata, impostare un server SNTP raggiungibile nel menu **MoscoGame**.

Con la configurazione standard serve una catena riconosciuta dal bundle di CA pubbliche ESP-IDF. Per una rete privata, dalla directory `firmware` estrarre soltanto il certificato pubblico della CA dedicata con `openssl x509 -in /percorso/ca.pem -out main/mosco_ca.pem`, poi compilare con `idf.py -DMOSCO_PRIVATE_CA=ON build`. Questa configurazione sostituisce il bundle. Per tornare alla modalità standard usare `idf.py -DMOSCO_PRIVATE_CA=OFF build`. Verificare che il nome DNS coincida con il certificato del server anche in LAN.

Creare localmente `mosco_cfg.csv` con i propri dati. I valori qui sotto sono segnaposto.

```csv
key,type,encoding,value
mosco,namespace,,
ssid,data,string,NOME_WIFI
wifi_pass,data,string,PASSWORD_WIFI
base_url,data,string,https://moscogame.example
token,data,string,TOKEN_DEL_MODULO
label,data,string,modulo-a
```

Sostituire la porta con quella della propria scheda. Il comando `write_partition` sostituisce la configurazione precedente della sola partizione `mosco_cfg`.

```sh
umask 077
MOSCO_PORT=/dev/ttyUSB0
python "$IDF_PATH/components/nvs_flash/nvs_partition_generator/nvs_partition_gen.py" \
  generate mosco_cfg.csv mosco_cfg.bin 0x4000
idf.py -p "$MOSCO_PORT" flash
python "$IDF_PATH/components/partition_table/parttool.py" --port "$MOSCO_PORT" \
  write_partition --partition-name=mosco_cfg --input mosco_cfg.bin
idf.py -p "$MOSCO_PORT" monitor
```

Con la scheda accesa selezionare **Aggiorna stato**. Online indica una richiesta negli ultimi 30 secondi. Una scheda libera riceve `idle`. Assegnare la scheda alla squadra con **Associa pulsante** o `POST /api/rooms/{id}/device` con `{"teamId":"…","controllerId":"…"}`. Per liberarla usare **Scollega pulsante** o aggiungere `/revoke` allo stesso percorso con lo stesso corpo. Ripetere solo l'assegnazione per ogni nuova partita. Una finestra appartiene a una singola assegnazione. Le pressioni ritardate della precedente vengono scartate.

Il vecchio endpoint senza `controllerId` emette ancora un token di 12 ore per una sola squadra e partita. Scollegare la vecchia associazione e scrivere una volta la nuova credenziale permanente per migrare. Non promuovere un token temporaneo esistente.

CSV e binario di configurazione contengono credenziali in chiaro e sono esclusi da Git. La partizione del prototipo è in chiaro. Una scheda smarrita va subito revocata con **Revoca credenziale** o `POST /api/controllers/{id}/revoke` con corpo `{}`. Nel test di sostituzione, verificare che la vecchia credenziale riceva HTTP 401 e che quella nuova funzioni dopo il provisioning. [Generatore NVS](https://docs.espressif.com/projects/esp-idf/en/v5.5/esp32/api-reference/storage/nvs_partition_gen.html) · [Gestione partizioni](https://docs.espressif.com/projects/esp-idf/en/v5.5/esp32/api-guides/partition-tables.html)

## Comportamento

| Stato indicato dal server | Azione alla pressione | Segnale |
| --- | --- | --- |
| `buzz` e armato | Richiede la prenotazione della finestra corrente | Impulso corto di invio, poi tre impulsi crescenti soltanto se la risposta HTTPS conferma la prenotazione per la squadra |
| `response` e armato | Segnala che la squadra ha finito di rispondere | Impulso di invio, poi due impulsi di conferma |
| `timer` e armato | Segnala fine prova e richiede la chiusura del timer | Impulso di invio, poi due impulsi di conferma |
| Rifiuto del server | La richiesta termina | Due impulsi discendenti |
| Finestra assente, disarmata, scaduta, rete o conferma indisponibili | Il dispositivo segnala indisponibilità | Un impulso lungo |

`GET /api/device` restituisce `window`, `mode`, `remainingMs`, `armed`, `won`. `POST /api/device` invia `window` e `requestId`. Entrambe le richieste usano `Authorization: Bearer …`. L’identificativo contiene la sessione casuale di avvio e il contatore della pressione. In caso di errore transitorio il dispositivo può ritentare una sola volta con lo stesso identificativo e la stessa finestra. Una pressione in coda scade al cambio finestra, alla disconnessione o al superamento della sua età massima. Lo stato locale scade anche se la lettura del server è troppo vecchia. Le azioni e le scadenze di gioco sono determinate dal server.

## Test e misure

Eseguire i test dalla radice del repository con un compilatore C.

```sh
sh firmware/test/run.sh
```

I test verificano rimbalzo, rilascio, pressione mantenuta, finestra e connessione, scadenze, identità di richiesta e limite dei ritentativi. Per il banco, montare due moduli con lo stesso profilo. Eseguire pressioni singole, rimbalzi, pulsante tenuto, Wi-Fi interrotto, riavvio, revoca e due pressioni nella stessa finestra. Verificare che soltanto il modulo vincitore emetta il segnale di assegnazione e che risposta e timer producano i rispettivi comandi.

Raccogliere il log seriale di ogni scheda. Le righe di misura contengono `MOSCO_TIMING,trasporto,modulo,request_id,fronte_us,primo_invio_us,fine_http_us,tentativi,esito`. Il timestamp di invio è preso prima della chiamata HTTPS. La fine include l’ultimo tentativo e il tempo trascorso fra i tentativi. I campioni senza invio usano `-1` per entrambi i timestamp HTTP. Il parser accetta righe nel medesimo formato anche da una futura implementazione con coordinatore.

```sh
python3 firmware/tools/compare_timing.py latency firmware/bench/modulo-a.log firmware/bench/modulo-b.log
```

Per misurare l’ordine fisico usare un segnale di riferimento comune e uno strumento di cattura. Registrare per ogni trasporto `transport,trial,device,request_id,reference_us,arrival_us`. I tempi nella prova devono essere sulla stessa base, o riportati a essa con una calibrazione e un’incertezza misurata. `arrival_us` è il tempo osservato dall’autorità del percorso e usa `-1` quando un evento non arriva. Registrare ogni ritrasmissione su una riga con lo stesso identificativo. Il confronto usa la prima ricezione di ogni identificativo e conta pareggi di misura, riordini e perdite.

```sh
python3 firmware/tools/compare_timing.py order --near-us 2000 firmware/bench/ordini.csv
```

`2000` µs è un esempio per selezionare i casi ravvicinati durante l’analisi. I contatori monotoni di due ESP32 partono da avvii diversi e non costituiscono una base tempi comune. La configurazione Wi-Fi iniziale disabilita il risparmio energetico della radio per rendere misurabile la prima configurazione con latenza contenuta. Il banco con coordinatore locale richiede un secondo adattatore di trasporto e un’autorità esplicita per la finestra. Il confronto offline del CSV consente di simulare la scelta del primo evento ricevuto mentre si prepara il banco. Flashing, misure radio e collaudo elettrico richiedono le schede fisiche.
