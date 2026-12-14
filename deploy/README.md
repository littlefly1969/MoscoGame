# MoscoGame su Ubuntu dietro Apache e Nginx

Il server Ubuntu AMD64 esegue Nginx, Docker e Compose v2. La macchina di ingresso usa Apache 2.4.47 o successivo. Il profilo Internet richiede un invito monouso per creare qualunque account, compreso il primo. La home e la richiesta di abbinamento TV sono raggiungibili prima del login. L'invito limita la registrazione. Prima di aprire il servizio a Internet valutare aggiornamenti, difese sul proxy, backup con prova di ripristino, monitoraggio, gestione degli account e verifica indipendente della sicurezza. Per una prova ristretta si può limitare anche l'accesso IP.

| Percorso | Configurazione |
| --- | --- |
| Browser, PWA, TV, ESP32 → Apache | HTTPS pubblico sulla porta 443 del dominio scelto. Per la parte in tempo reale i browser usano WSS su `/hub`. |
| Apache → Nginx | HTTPS sulla porta 9443 dedicata, raggiungibile solo dalla macchina Apache. Nome TLS interno `moscogame-ingress.internal`. |
| Nginx → gioco | HTTPS su `127.0.0.1:8443`, certificato per `moscogame-app.internal`. |
| Gioco → PostgreSQL 18 | Loopback nello stesso spazio di rete Docker. Nessuna porta del database pubblicata. |

## 1. Scegliere il rilascio

Da [GitHub Actions](https://github.com/littlefly1969/MoscoGame/actions/workflows/verify.yml) scegliere una verifica **push** riuscita sul ramo **main**. Scaricare un solo pacchetto da **Artifacts**. L'immagine contiene API e PWA compilate insieme da GitHub. I profili non contengono segreti. Installare su Ubuntu con Docker Engine aggiornato, Compose v2 recente, Bash, Python 3, OpenSSL, curl e unzip. Servono permessi Docker. Usare un utente fidato dedicato. Il primo avvio scarica anche PostgreSQL 18.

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

Sostituire il dominio e gli indirizzi di esempio. `--apache` è l'IP sorgente visto da Nginx. Controllare che la rete Docker proposta `172.30.78.0/24` sia libera, altrimenti passare una diversa rete privata /24 con `--net` alla prima esecuzione. Per una prova limitata, sostituire `--internet` con `--players 192.0.2.0/24` usando gli IP o le reti dei giocatori visti da Apache.

```bash
python3 deploy/prepare.py --host gioco.example.org --apache 192.0.2.5 --internet
bash deploy/run.sh moscogame-amd64.tar.gz
```

Con GHCR la seconda riga diventa `bash deploy/run.sh`. Lo script controlla l'identità dell'immagine, avvia Compose con `--no-build` e verifica HTTPS sul loopback. Il risultato atteso è `{"status":"ok"}`. Il percorso di installazione è diverso dal profilo di sviluppo con registrazione aperta della radice del repository.

`deploy/.env` contiene le credenziali generate. In `deploy/certs` risiedono la CA locale e le chiavi. Custodire separatamente un backup cifrato di questi file. Non copiare le chiavi su Apache, sui client, in Git o nella chat. Per gli inviti è obbligatorio mantenere `MOSCO_INVITE_ONLY=true` come impostato nel Compose server.

## 3. Nginx sullo stesso Ubuntu

Usare una porta 9443 dedicata. Limitare al solo IP della macchina Apache anche nel firewall. Verificare che non siano attivi su questa porta altri virtual host o riscritture globali di `real_ip_header`. Il controllo della sorgente deve usare l'IP della connessione Apache. Conservare eventuali configurazioni esistenti prima di installare i file. Il modello richiede inclusione nel contesto `http` di Nginx.

```bash
sudo install -d -m 755 /etc/moscogame
sudo install -m 644 deploy/certs/ca.pem deploy/certs/ingress.pem /etc/moscogame/
sudo install -m 600 deploy/certs/ingress.key /etc/moscogame/
sudo install -m 644 deploy/rendered/nginx.conf /etc/nginx/conf.d/moscogame.conf
sudo nginx -t && sudo systemctl reload nginx
```

Copiare tramite un canale amministrativo protetto **solo** `deploy/certs/ca.pem` e `deploy/rendered/apache.conf` nella home dell'amministratore del server Apache. Il primo è il certificato pubblico della CA interna.

## 4. Ingresso Apache, DNS e TLS

Il record A del dominio deve raggiungere l'IP pubblico di ingresso di Apache. Usare AAAA solo se anche IPv6 arriva a quel server. Se presente, il router inoltra la porta 443 ad Apache. Non esporre 9443, 8443 o 5432 al pubblico. Per la LAN scegliere DNS interno verso Apache o NAT loopback. Il certificato pubblico e la chiave devono già essere disponibili per il dominio. Il modello usa i percorsi Let's Encrypt standard. Adeguarli se sono diversi. Gestire l'eventuale porta 80 con la politica di rinnovo e redirect del server esistente.

Solo su Apache, configurare il DNS interno o aggiungere una riga in `/etc/hosts` sostituendo l'indirizzo con quello di Ubuntu. Mantenere la risoluzione pubblica del dominio separata.

```text
192.0.2.80 moscogame-ingress.internal
```

Su Apache Debian/Ubuntu, dopo aver esaminato lo snippet generato e verificato che il virtual host non esista già, eseguire dalla home che contiene i due file trasferiti.

```bash
sudo install -d -m 755 /etc/moscogame
sudo install -m 644 ca.pem /etc/moscogame/ca.pem
curl --cacert ca.pem -H 'Host: gioco.example.org' https://moscogame-ingress.internal:9443/health
sudo a2enmod ssl headers proxy proxy_http
sudo install -m 644 apache.conf /etc/apache2/sites-available/moscogame.conf
sudo a2ensite moscogame
sudo apachectl configtest && sudo systemctl reload apache2
```

Il modello presuppone che Apache riceva direttamente il client. Sostituisce gli header di inoltro con l'indirizzo effettivo. Nginx accetta solo Apache e trasmette un singolo IP al backend. Compose considera attendibile il gateway della sua rete locale e il loopback. Se è presente un ulteriore CDN o proxy verificare l'intera catena prima dell'apertura. I proxy devono consentire l'upgrade WebSocket e mantenere il dominio pubblico. Disattivare la registrazione di cookie, token, corpi delle richieste e query sensibili anche in eventuali log globali.

## 5. Primo accesso e inviti

Dal telefono verificare `https://gioco.example.org/health` e `https://gioco.example.org/api/registration`. I risultati attesi sono `{"status":"ok"}` e `{"inviteOnly":true}`. In caso contrario tenere chiuso l'ingresso e controllare il servizio attivo. Dalla directory di installazione su Ubuntu eseguire:

```bash
bash deploy/invite.sh
```

Il codice di 32 caratteri vale 30 minuti e crea un account autorizzato a emettere inviti. Usarlo personalmente in **Regia → Prima volta? Registrati**. Una nuova esecuzione invalida ogni codice amministrativo ancora in attesa. Proteggere l'accesso a Docker e al terminale. Lo script consente di creare altri gestori in caso di necessità.

Nella regia usare **Genera invito** per ciascun partecipante. Gli inviti normali valgono 24 ore e si usano una sola volta. È possibile revocare tutti quelli emessi dal proprio account e ancora in attesa. Ogni invitato può creare partite e amministrare le proprie. Solo i gestori possono invitare nuovi account. Per unirsi a una stanza serve separatamente il suo codice o QR. La TV si abbina con il codice della schermata `/tv`. Per l'APK usare l'origine pubblica HTTPS senza percorso. Gli ESP32 usano lo stesso indirizzo come `base_url`.

## 6. Aggiornamenti e ripristino

- Prima di ogni aggiornamento sospendere le partite, conservare il rilascio precedente e creare un backup protetto del database. Provare il ripristino su un'istanza separata. Il dump contiene informazioni private.
- Estrarre il nuovo pacchetto nello stesso percorso mantenendo `deploy/.env`, `deploy/certs` e il volume PostgreSQL. Rieseguire il comando di avvio del punto 2. Per ripristinare il rilascio precedente usare i suoi file e la sua immagine. Se lo schema è incompatibile, ripristinare anche il backup in un volume separato. Non eseguire `down -v`.
- Verificare lo stato con `docker compose -f deploy/compose.yaml ps`. Per la diagnosi usare `docker compose -f deploy/compose.yaml logs --tail 60 game` e rimuovere i dati personali prima di condividere i log.
- I certificati interni durano 365 giorni. Prima della scadenza rieseguire `prepare.py` con gli stessi argomenti e `--renew`, reinstallare i file Nginx del punto 3 e ricreare il servizio con `docker compose -f deploy/compose.yaml up -d --force-recreate --no-deps --no-build game`. La CA interna dura 10 anni e va ruotata su entrambi i server con anticipo. Il certificato pubblico di Apache segue un rinnovo indipendente.

```bash
umask 077
docker compose -f deploy/compose.yaml exec -T database pg_dump -U postgres -d mosco -Fc > "mosco-$(date -u +%Y%m%dT%H%M%SZ).dump"
```

Riferimenti tecnici · [Apache proxy e WebSocket](https://httpd.apache.org/docs/2.4/mod/mod_proxy.html) · [Apache TLS](https://httpd.apache.org/docs/2.4/mod/mod_ssl.html) · [Nginx WebSocket](https://nginx.org/en/docs/http/websocket.html) · [Verifica TLS upstream](https://nginx.org/en/docs/http/ngx_http_proxy_module.html#proxy_ssl_verify)
