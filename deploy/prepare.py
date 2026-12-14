#!/usr/bin/env python3
"""Create local secrets and render two proxy snippets. Never change live services."""
import argparse
import ipaddress
import os
from pathlib import Path
import re
import secrets
import subprocess
import tempfile

os.chdir(Path(__file__).resolve().parent)
os.umask(0o077)
parser = argparse.ArgumentParser()
parser.add_argument("--host", required=True, help="Nome DNS pubblico")
ingress = parser.add_mutually_exclusive_group(required=True)
ingress.add_argument("--apache", type=ipaddress.IPv4Address, help="IP di Apache visto da Nginx")
ingress.add_argument("--direct", action="store_true", help="HTTPS direttamente su Nginx")
parser.add_argument("--nginx", type=ipaddress.IPv4Address, help="IPv4 di Nginx per HTTP transitorio sulla LAN")
access = parser.add_mutually_exclusive_group(required=True)
access.add_argument("--players", nargs="+", help="IP o reti dei giocatori visti da Apache")
access.add_argument("--internet", action="store_true", help="Accesso Internet, registrazione solo su invito")
parser.add_argument("--net", default="172.30.78.0/24", help="Rete Docker privata, solo al primo avvio")
parser.add_argument("--renew", action="store_true", help="Rinnova i certificati interni")
args = parser.parse_args()
host = args.host.lower()
if not re.fullmatch(r"(?=.{1,253}$)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}", host):
    parser.error("Nome DNS non valido")
edge = args.direct or args.nginx is not None
if args.direct and args.nginx:
    parser.error("Usa --direct senza --nginx")
if edge and args.renew:
    parser.error("Questo profilo non usa certificati interni")
private = [ipaddress.ip_network(cidr) for cidr in ("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16")]
for address in (args.apache, args.nginx):
    if address and (address.is_unspecified or address.is_multicast):
        parser.error("IP proxy non valido")
    if edge and address and not (address.is_loopback or any(address in lan for lan in private)):
        parser.error("Il collegamento HTTP interno richiede indirizzi privati")
net = ipaddress.ip_network(args.net)
if (net.version != 4 or net.prefixlen != 24 or not any(net.subnet_of(n) for n in private)
        or any(ip in net for ip in (args.apache,args.nginx) if ip)):
    parser.error("Scegli una rete Docker privata /24 separata dalla LAN")
players = [ipaddress.ip_network(s, strict=True) for s in (args.players or [])]
if any(s.prefixlen == 0 for s in players):
    parser.error("Limita l'accesso agli indirizzi dei partecipanti")

def ssl(*params):
    subprocess.run(["openssl", *params], check=True)

def issue(name, label, directory):
    key = directory / (name + ".key")
    pem = directory / (name + ".pem")
    req = directory / (name + ".csr")
    ext = directory / "ext"
    ext.write_text(f"subjectAltName=DNS:{label}\nbasicConstraints=critical,CA:FALSE\n"
                   "keyUsage=critical,digitalSignature,keyEncipherment\nextendedKeyUsage=serverAuth\n")
    ssl("genrsa", "-out", key, "3072")
    ssl("req", "-new", "-key", key, "-subj", "/CN=" + label, "-out", req)
    ssl("x509", "-req", "-in", req, "-CA", ca, "-CAkey", ca_key,
        "-set_serial", "0x" + secrets.token_hex(16), "-days", "365", "-extfile", ext, "-out", pem)
    ssl("verify", "-CAfile", ca, "-verify_hostname", label, pem)

certs, rendered, env = Path("certs"), Path("rendered"), Path(".env")
ca, ca_key = certs / "ca.pem", certs / "ca.key"
rendered.mkdir(exist_ok=True)
fresh = not env.exists()
if fresh:
    if args.renew or (certs.exists() and any(certs.iterdir())):
        parser.error("Profilo incompleto. Ripristina la configurazione esistente da backup.")
    if not edge:
        certs.mkdir(exist_ok=True)
        pfx_password = secrets.token_hex(24)
        ssl("genrsa", "-out", ca_key, "3072")
        ssl("req", "-new", "-x509", "-days", "3650", "-subj", "/CN=MoscoGame Internal CA",
            "-addext", "basicConstraints=critical,CA:TRUE,pathlen:0",
            "-addext", "keyUsage=critical,keyCertSign,cRLSign", "-key", ca_key, "-out", ca)
    with env.open("x") as f:
        f.write(f"GAME_HOST={host}\nMOSCO_NET={str(net.network_address).rsplit('.',1)[0]}\n"
                f"DB_PASSWORD={secrets.token_hex(24)}\nDB_ADMIN_PASSWORD={secrets.token_hex(24)}\n")
        f.write("MOSCO_TRANSPORT=http\n" if edge else f"PFX_PASSWORD={pfx_password}\n")
else:
    config = dict(line.split("=", 1) for line in env.read_text().splitlines()
                  if "=" in line and not line.startswith("#"))
    if config.get("GAME_HOST") != host or not all(config.get(k) for k in ("DB_PASSWORD","DB_ADMIN_PASSWORD")):
        parser.error("Dominio diverso o credenziali assenti. Verifica deploy/.env")
    if edge and config.get("MOSCO_TRANSPORT","tls") == "tls":
        # Explicit switch to the internal HTTP profile. Keep data and old keys for rollback.
        with env.open("a") as f:
            f.write("\nMOSCO_TRANSPORT=http\n")
    if not edge:
        if config.get("MOSCO_TRANSPORT","tls") != "tls" or not ca.is_file():
            parser.error("Profilo HTTP esistente. Specifica --nginx insieme ad --apache oppure usa --direct")
        pfx_password = config["PFX_PASSWORD"]
if not edge and (fresh or args.renew):
    ssl("x509", "-in", ca, "-noout", "-checkend", str(366*86400))
    with tempfile.TemporaryDirectory(dir=certs) as td:
        tmp = Path(td)
        issue("ingress", "moscogame-ingress.internal", tmp)
        issue("app", "moscogame-app.internal", tmp)
        os.environ["PFX_PASSWORD"] = pfx_password
        ssl("pkcs12", "-export", "-out", tmp / "game.pfx", "-inkey", tmp / "app.key",
            "-in", tmp / "app.pem", "-passout", "env:PFX_PASSWORD")
        (tmp / "game.pfx").chmod(0o644)
        for file in ("ingress.pem", "ingress.key", "game.pfx"):
            (tmp / file).replace(certs / file)


def render(template, name, **values):
    content = Path(template + ".conf.in").read_text()
    before, ssl_options = content.split("@SSL_BEGIN@\n")
    options, after = ssl_options.split("@SSL_END@\n")
    content = before + ("" if edge else options) + after
    for key, value in dict(HOST=host, **values).items():
        content = content.replace(f"@{key}@", value)
    if re.search(r"@[A-Z_]+@", content):
        raise ValueError("Configurazione incompleta")
    (rendered / (name + ".conf")).write_text(content)


backend = "http://127.0.0.1:8180" if edge else "https://127.0.0.1:8443"
if args.apache:
    upstream = f"http://{args.nginx}:9080" if edge else "https://moscogame-ingress.internal:9443"
    access = "all granted" if args.internet else "ip " + " ".join(str(s) for s in players)
    render("apache", "apache", UPSTREAM=upstream, ACCESS=access)
    if edge:
        listener = f"""    listen {args.nginx}:9080;
    server_name {host};"""
    else:
        listener = f"""    listen 9443 ssl;
    server_name moscogame-ingress.internal {host};
    ssl_certificate /etc/moscogame/ingress.pem;
    ssl_certificate_key /etc/moscogame/ingress.key;
    ssl_protocols TLSv1.2 TLSv1.3;"""
    listener += f"\n    allow {args.apache};\n    deny all;"
    render("nginx", "nginx", LISTENER=listener, BACKEND=backend, CLIENT="$http_x_forwarded_for")
if edge:
    direct = f"""    listen 443 ssl;
    server_name {host};
    ssl_certificate /etc/letsencrypt/live/{host}/fullchain.pem;
    ssl_certificate_key /etc/letsencrypt/live/{host}/privkey.pem;
    ssl_protocols TLSv1.2 TLSv1.3;"""
    if players:
        direct += "".join(f"\n    allow {network};" for network in players) + "\n    deny all;"
    render("nginx", "nginx-direct", LISTENER=direct, BACKEND=backend, CLIENT="$remote_addr")
print("File pronti in deploy/rendered. Nessun servizio è stato modificato.")
