# MoscoGame su Ubuntu dietro Apache e Nginx

Il server Ubuntu AMD64 esegue Nginx, Docker e Compose v2. La macchina di ingresso usa Apache 2.4.47 o successivo. Il profilo Internet richiede un invito monouso per creare qualunque account, compreso il primo. La home e la richiesta di abbinamento TV sono raggiungibili prima del login. L'invito limita la registrazione. Prima di aprire il servizio a Internet valutare aggiornamenti, difese sul proxy, backup con prova di ripristino, monitoraggio, gestione degli account e verifica indipendente della sicurezza. Per una prova ristretta si può limitare anche l'accesso IP.

| Percorso | Configurazione |
| --- | --- |
| Browser, PWA, TV, ESP32 → Apache | HTTPS pubblico sulla porta 443 del dominio scelto. Per la parte in tempo reale i browser usano WSS su `/hub`. |
| Apache → Nginx, solo nella fase transitoria | HTTP su IP privato, porta 9080. Nginx ammette l'IP di Apache. |
| Nginx → gioco | HTTP su `127.0.0.1:8180`. La porta viene pubblicata solo sul loopback di Ubuntu. |
| Gioco → PostgreSQL 18 | Loopback nello stesso spazio di rete Docker. Nessuna porta del database pubblicata. |

**Rischio della fase transitoria.** Sulla LAN fra Apache e Nginx transitano in chiaro password, cookie, inviti e token. Limitare la porta 9080 nel firewall al solo indirizzo di Apache e usare questo profilo su una rete fidata e isolata. La restrizione per IP non cifra il traffico. Mantenere TLS interno se sulla rete possono esserci dispositivi non fidati. Limitare l'accesso locale a Ubuntu e al bridge Docker. Usare Docker Engine aggiornato (28 o successivo per l'isolamento delle porte pubblicate sul loopback).

Quando si rimuove Apache, Nginx termina direttamente HTTPS e rimane un solo tratto HTTP locale. Vedere il punto 6. Il profilo precedente con certificati interni è ancora disponibile al punto 8.

## 1. Scegliere il rilascio

Da [GitHub Actions](https://github.com/littlefly1969/MoscoGame/actions/workflows/verify.yml) scegliere una verifica **push** riuscita sul ramo **main**. Scaricare un solo pacchetto da **Artifacts**. L'immagine contiene API, servizio AI e PWA compilati insieme da GitHub. I profili non contengono segreti. Installare su Ubuntu con Docker Engine aggiornato, Compose v2 recente, Bash, Python 3, OpenSSL, curl e unzip. Servono permessi Docker. Usare un utente fidato dedicato. Il primo avvio scarica anche PostgreSQL 18.

- **MoscoGame-Ubuntu-amd64** contiene l'immagine compressa e i file server. Rimane in Actions per 7 giorni. È la via più semplice per la prima prova.
- **MoscoGame-GHCR** contiene solo i file server e il digest del pacchetto su GitHub Container Registry. Rimane per 30 giorni. È la via consigliata per gli aggiornamenti. Il server scarica solo gli strati necessari. Se il pacchetto è privato, usare `docker login ghcr.io -u NOME_GITHUB` e fornire al prompt un token personale classic con `read:packages` di un account autorizzato. Tenere il token fuori da file e cronologia della shell. [Documentazione GHCR](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-container-registry).

Trasferire lo ZIP scelto nella home dell'utente su Ubuntu. Eseguire i comandi da una directory dedicata. Usare solo archivi del repository verificato. Conservare separatamente il pacchetto precedente.

```bash
mkdir -p -m 700 ~/moscogame
cd ~/moscogame
unzip ~/MoscoGame-Ubuntu-amd64.zip
tar -xzf moscogame-server.tar.gz
```

Per il profilo GHCR sostituire le ultime due righe con `unzip ~/MoscoGame-GHCR.zip` e `tar -xzf moscogame-ghcr.tar.gz`.

## 2. Configurare il servizio su Ubuntu

Negli esempi `10.20.0.5` è il mittente Apache visto da Nginx, `10.20.0.80` l'IP privato di Ubuntu. Sostituire entrambi e il dominio. Verificare che le porte 8180 e 9080 e la rete Docker proposta `172.30.78.0/24` siano libere. Per cambiare la rete passare `--net` con una diversa rete privata /24 alla prima esecuzione. Per una prova ristretta sostituire `--internet` con `--players 10.20.0.0/24` indicando le reti dei giocatori viste dal proxy pubblico.

```bash
python3 deploy/prepare.py --host gioco.example.org --apache 10.20.0.5 --nginx 10.20.0.80 --internet
bash deploy/run.sh moscogame-amd64.tar.gz
```

Con GHCR la seconda riga diventa `bash deploy/run.sh`. L'avvio verifica l'identità dell'immagine, usa Compose con `--no-build` e controlla la salute sul loopback. Attendere `{"status":"ok"}`. Conservare un backup protetto di `deploy/.env`. Gli inviti sono obbligatori nel profilo server. Tenere separata l'installazione di sviluppo nella radice del repository.

Lo script genera tre file in `deploy/rendered`. Per la fase transitoria usare `nginx.conf` e `apache.conf`. Riservare `nginx-direct.conf` per il passaggio definitivo. Se si installa direttamente senza Apache, usare `--direct` al posto di entrambe le opzioni `--apache` e `--nginx` e seguire il punto 6.

## 3. Nginx sullo stesso Ubuntu

Verificare che `conf.d/*.conf` sia incluso nel blocco `http`. Il listener 9080 deve essere dedicato. Evitare regole globali di riscrittura dell'IP sorgente sul listener interno. Nginx deve vedere l'indirizzo reale di Apache. Esaminare i file generati, verificare gli eventuali siti esistenti e salvare una copia della configurazione prima di sostituirla.

```bash
sudo install -m 644 deploy/rendered/nginx.conf /etc/nginx/conf.d/moscogame.conf
sudo nginx -t && sudo systemctl reload nginx
```

Trasferire soltanto `deploy/rendered/apache.conf` nella home dell'amministratore del server Apache. Non occorrono CA interna o modifiche a `/etc/hosts`.

## 4. Ingresso Apache, DNS e TLS

Indirizzare il DNS pubblico verso Apache e, se presente, il NAT della porta 443 verso la macchina Apache. Configurare AAAA solo se IPv6 raggiunge lo stesso servizio. Non esporre 9080, 8180 o 5432 a Internet. Sulla LAN usare DNS interno verso Apache o NAT loopback.

Su Apache controllare `sudo certbot certificates`. Il modello presuppone che il certificato pubblico sia già disponibile in `/etc/letsencrypt/live/gioco.example.org/`. Se il nome della cartella è diverso, ad esempio in presenza di wildcard, adeguare i due percorsi nel file prima di abilitarlo. Usare la procedura abituale di Certbot per emissione, rinnovo e reload. Mantenere la gestione già attiva della porta 80 per la validazione e il redirect.

Da Apache (Debian o Ubuntu), verificare prima il collegamento riservato. L'header del test simula quello impostato dal VirtualHost HTTPS. Controllare che il VirtualHost non sia già definito.

```bash
curl -fsS -H 'X-Forwarded-For: 127.0.0.1' http://10.20.0.80:9080/health
sudo a2enmod ssl headers proxy proxy_http
sudo install -m 644 apache.conf /etc/apache2/sites-available/moscogame.conf
sudo a2ensite moscogame
sudo apachectl configtest && sudo systemctl reload apache2
```

Apache sostituisce gli header inoltrati dal browser. Nginx filtra il peer e trasmette un singolo IP a Kestrel. Solo il profilo HTTP abilita `MOSCO_TRUST_PROXY_HTTPS` con i proxy espliciti del bridge Docker. Una richiesta HTTP diretta senza indirizzo valido e protocollo HTTPS dichiarato dal proxy viene rifiutata. Limitare anche i log di eventuali proxy aggiuntivi per non registrare token, cookie o codici di gioco.

## 5. Primo accesso e inviti

Dal telefono verificare `https://gioco.example.org/health` e `https://gioco.example.org/api/registration`. I risultati attesi sono `{"status":"ok"}` e `{"inviteOnly":true}`. In caso contrario tenere chiuso l'ingresso e controllare il servizio attivo. Dalla directory di installazione su Ubuntu eseguire:

```bash
bash deploy/invite.sh
```

Il codice di 32 caratteri vale 30 minuti e crea un account autorizzato a emettere inviti. Usarlo personalmente in **Regia → Prima volta? Registrati**. Una nuova esecuzione invalida ogni codice amministrativo ancora in attesa. Proteggere l'accesso a Docker e al terminale. Lo script consente di creare altri gestori in caso di necessità.

Chi gioca può entrare da ospite con QR o codice della partita e soprannome. Conservare il codice all’interno del gruppo. Nella regia usare **Genera invito** per chi vuole creare un account. Gli inviti normali valgono 24 ore e si usano una sola volta. È possibile revocare tutti quelli emessi dal proprio account e ancora in attesa. Ogni invitato può creare partite e amministrare le proprie. Solo i gestori possono invitare nuovi account. Per unirsi a una stanza serve separatamente il suo codice o QR. La TV si abbina con il codice della schermata `/tv`. Per l'APK usare l'origine pubblica HTTPS senza percorso. Gli ESP32 usano lo stesso indirizzo come `base_url`.

### Collegare ChatGPT sul server personale

Il rilascio avvia anche `ai` dalla stessa immagine. Non servono nuove porte in ingresso, modifiche al proxy o chiavi API. Consentire le connessioni HTTPS in uscita verso OpenAI. Da Ubuntu, nella cartella `deploy`, verificare `docker compose ps` e, in caso di problemi, `docker compose logs --tail 40 ai`. Lo stato del container verifica il socket locale. Per provare l’accesso al modello seguire la [procedura di associazione](../tools/plus/README.md) dalla regia e generare una carta.

Il gioco monta solo il volume del socket. Il servizio AI mantiene il file cifrato AES-GCM nel volume `plan-data` e la chiave separatamente in `plan-key`. Entrambi persistono agli aggiornamenti. Non usare `docker compose down -v`. Proteggere i backup separatamente e non avviare copie concorrenti della stessa sessione. Ripristinare versioni vecchie dei token dopo un rinnovo può richiedere nuove autorizzazioni. Se si perdono i volumi, revocare anche in ChatGPT e rifare l’associazione.

### Echo facoltativo

Il [telecomando .NET](../tools/alexa-dotnet/README.md) è incluso come opzione sperimentale, **disattivata per impostazione predefinita**. Per il collaudo con un solo Echo, apri **Regia → Le mie risorse → Telecomando Echo**, genera il codice monouso e segui la procedura sul server. Non migrare i profili esistenti prima del collaudo dal vivo e non avviare entrambi i connettori per lo stesso dispositivo. La revoca lato Amazon va eseguita manualmente.

Per i profili Node già configurati, la [guida al servizio Echo](../tools/alexa/SERVER.md) descrive il primo collegamento dal PC via SSH e l’avvio sul server. Dopo ogni aggiornamento rieseguire `bash deploy/echo.sh start salotto` dalla radice per ciascun nome configurato. Il gioco e ChatGPT non richiedono il servizio Echo.

## 6. Passare da Apache a Nginx diretto

Il dominio e il backend restano invariati. Prima della commutazione predisporre con Certbot su Ubuntu un certificato pubblico valido per lo stesso dominio, includendo il rinnovo e il reload di Nginx. Si può usare la validazione DNS durante la transizione. Controllare i percorsi effettivi nel file `nginx-direct.conf`. Se si usa IPv6, adattare anche i listener.

Verificare che Nginx possa gestire il nome sulla porta 443. Salvare la versione transitoria del file fuori da `conf.d`. Installare **solo uno** dei due file Nginx alla volta, per evitare duplicazioni. Coordinare la modifica con il passaggio del traffico all'ingresso di Ubuntu. Se la porta 443 pubblica serve altri siti Apache, pianificare prima la loro migrazione o usare un ingresso dedicato.

```bash
sudo install -m 644 deploy/rendered/nginx-direct.conf /etc/nginx/conf.d/moscogame.conf
sudo nginx -t && sudo systemctl reload nginx
curl --resolve gioco.example.org:443:10.20.0.80 https://gioco.example.org/health
```

Aggiornare DNS e NAT dove necessario. Verificare accesso, inviti, TV e WebSocket dall'esterno. Chiudere la regola per 9080 e disabilitare il vecchio sito Apache. In caso di problemi ripristinare file e instradamento precedenti. Non occorre ricreare i container.

## 7. Aggiornamenti e ripristino

### Script permanente per il server Ubuntu

Una volta sola, nella cartella che contiene `deploy/`, salva lo script e controlla la sintassi prima di sostituire la copia esistente.

```bash
curl -fsSLo aggiorna.sh.nuovo https://raw.githubusercontent.com/littlefly1969/MoscoGame/main/deploy/aggiorna.sh
bash -n aggiorna.sh.nuovo && mv -fT aggiorna.sh.nuovo aggiorna.sh
```

- `bash aggiorna.sh --verifica` mostra la versione installata e l’ultima pubblicata. Legge GitHub e Docker, lascia inalterata l’installazione.
- A partita ferma esegui `bash aggiorna.sh`. Se la versione è già attiva, i servizi rimangono in esecuzione. Altrimenti lo script scarica l’immagine per digest, controlla il suo ID e avvia l’aggiornamento della release. Mantiene i volumi, le configurazioni e le chiavi. Aggiorna l’APK sul dominio configurato e riavvia i profili Echo gestiti già attivi. Non crea backup automatici.
- Lo script si esegue a richiesta. Usa le API pubbliche di GitHub, il client Docker del server e l’eventuale accesso GHCR già configurato. Richiede un’installazione Compose esistente con database in esecuzione, Python 3, Bash, curl e flock.
- Vengono accettati solo i push su `main` con i controlli superati e la pubblicazione conclusa. Il passaggio `MoscoGame release` e i metadati `mosco-release-…` riportano digest e ID verificati in CI. Se questi dati mancano, GitHub è irraggiungibile o la versione è precedente o divergente, lo script si ferma prima di sostituire il servizio.

### Procedura manuale e ripristino

- Prima di ogni aggiornamento sospendere le partite, conservare il rilascio precedente e creare un backup protetto del database. Provare il ripristino su un'istanza separata. Il dump contiene informazioni private.
- Estrarre il nuovo pacchetto nello stesso percorso mantenendo `deploy/.env`, `deploy/certs` e il volume PostgreSQL. Rieseguire il comando di avvio del punto 2. Per ripristinare il rilascio precedente usare i suoi file e la sua immagine. Se lo schema è incompatibile, ripristinare anche il backup in un volume separato. Non eseguire `down -v`.
- Verificare lo stato con `docker compose -f deploy/compose.yaml ps`. Per la diagnosi usare `docker compose -f deploy/compose.yaml logs --tail 60 game` e rimuovere i dati personali prima di condividere i log.


```bash
umask 077
docker compose -f deploy/compose.yaml exec -T database pg_dump -U postgres -d mosco -Fc > "mosco-$(date -u +%Y%m%dT%H%M%SZ).dump"
```

## 8. Compatibilità con TLS interno

Il comando della prima versione con `--apache` da solo, senza `--nginx`, mantiene TLS su ogni tratto e le porte 9443 e 8443. Restano valide le [istruzioni del profilo cifrato](https://github.com/littlefly1969/MoscoGame/blob/27124c3707267f31df5ec7e501a1889377384482/deploy/README.md#3-nginx-sullo-stesso-ubuntu). Per passare da quel profilo al nuovo, salvare prima `.env`, configurazioni, certificati e database, sospendere le partite e seguire i punti 2–4 usando entrambe le opzioni IP. Questo cambia il trasporto, mantenendo le password. Per il ritorno al profilo cifrato ripristinare anche il precedente `.env`. I certificati storici rimangono sul disco, fuori dal container HTTP.

I certificati interni durano 365 giorni. Prima della scadenza rieseguire `prepare.py` con gli stessi argomenti e `--renew`, reinstallare i file Nginx e i certificati come al punto 3 della guida del profilo cifrato e ricreare il servizio con `docker compose -f deploy/compose.yaml up -d --force-recreate --no-deps --no-build game`. La CA interna dura 10 anni e va ruotata su entrambi i server con anticipo. Il certificato pubblico di Apache segue un rinnovo indipendente.

Riferimenti tecnici · [Porte Docker](https://docs.docker.com/engine/network/port-publishing/) · [Proxy in ASP.NET Core](https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer) · [Apache proxy e WebSocket](https://httpd.apache.org/docs/2.4/mod/mod_proxy.html) · [Apache TLS](https://httpd.apache.org/docs/2.4/mod/mod_ssl.html) · [Nginx WebSocket](https://nginx.org/en/docs/http/websocket.html) · [Verifica TLS upstream](https://nginx.org/en/docs/http/ngx_http_proxy_module.html#proxy_ssl_verify)

### Hardening del profilo Internet

PostgreSQL 18 è fissato al digest dell'indice multiarch ufficiale, identico nelle prove CI e nei due Compose. Per aggiornarlo, modificare deliberatamente i tre riferimenti in un solo commit e verificare migrazione, avvio e ripristino prima del rilascio. Non cambiare major version senza un piano di migrazione.

Gli access log MoscoGame registrano IP, orario, metodo, percorso senza query string, esito, dimensione e durata. Non registrano cookie, header Authorization, corpo delle richieste o query. Apache scrive in `/var/log/apache2/moscogame-access.log` e Nginx in `/var/log/nginx/moscogame-access.log`. Su Ubuntu verificare con `sudo logrotate --debug /etc/logrotate.conf` che la regola di Apache includa `/var/log/apache2/*.log`. Su altri sistemi predisporre la directory e la rotazione prima di ricaricare il proxy. Se si aggiorna un impianto esistente, rigenerare e installare il virtual host aggiornato, verificare con `sudo apachectl configtest` e ricaricare Apache. Conservare la regola dedicata al vecchio log finché il vecchio percorso riceve scritture. Evitare di aggiungere una seconda regola sul nuovo file.

Per Nginx verificare che la regola distribuita dal pacchetto includa `/var/log/nginx/*.log`; mantenere sette rotazioni giornaliere e riaprire i file con il meccanismo della distribuzione. Evitare regole sovrapposte. Proteggere i log anche da utenti non amministratori. I log contengono indirizzi IP; limitare la conservazione ai fini di sicurezza e verificare la politica dei backup. Anche i log di errore degli altri proxy vanno controllati.

`faces` è un servizio isolato con filesystem in sola lettura, socket Unix dedicato, memoria, CPU e numero di processi limitati; non monta database, segreti o socket dei connettori. Il database ascolta soltanto sul loopback del suo namespace di rete. Per compatibilità con il rilascio a immagine singola i binari Python restano nell'immagine, ma l'API non li esegue. Le wheel sono fissate per hash. Se il servizio foto è assente, l'archivio e il caricamento manuale continuano a funzionare.

Le sole fonti automatiche dei [ritratti](../docs/MORPHING.md) sono Wikipedia (italiano e inglese) e Wikimedia Commons. Servono connessioni HTTPS in uscita verso it.wikipedia.org, en.wikipedia.org, commons.wikimedia.org e upload.wikimedia.org. Nessuna credenziale del gioco viene inviata. I metadati indicizzati possono essere obsoleti. Verifica identità, autore, licenza e condizioni sulla pagina originale prima di approvare. Con **Riprova dalla prima pagina** si riavvia la ricerca della foto mantenendo la scheda, senza richiamare ChatGPT.


## Aggiornamenti Fire TV

Il pacchetto ufficiale include la release TV per `moscogame.littlefly.it`. Quando `GAME_HOST` corrisponde, `bash deploy/run.sh` firma e pubblica `/tv.apk` e `/tv.txt`. Per un altro dominio compilare la TV con l’origine corretta nel workflow. L’APK è pubblico e non contiene credenziali. Il collegamento alla partita richiede sempre l’abbinamento.

Conserva il volume privato `moscogame-server_tv-key` anche in caso di migrazione. Contiene l’identità di firma delle installazioni esistenti. Il server web ha accesso solo in lettura a `tv-public`. La perdita della chiave impedisce futuri aggiornamenti compatibili. Il ripristino delle carte non tocca questi volumi. Per verificare la distribuzione apri `https://moscogame.littlefly.it/tv.txt` e controlla che mostri versione e SHA-256. Vedi la [guida TV](../tv/README.md).
