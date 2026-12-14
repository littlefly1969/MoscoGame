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
parser.add_argument("--apache", required=True, type=ipaddress.ip_address, help="IP di Apache visto da Nginx")
access = parser.add_mutually_exclusive_group(required=True)
access.add_argument("--players", nargs="+", help="IP o reti dei giocatori visti da Apache")
access.add_argument("--internet", action="store_true", help="Accesso Internet, registrazione solo su invito")
parser.add_argument("--net", default="172.30.78.0/24", help="Rete Docker privata, solo al primo avvio")
parser.add_argument("--renew", action="store_true", help="Rinnova i certificati interni")
args = parser.parse_args()
host = args.host.lower()
if not re.fullmatch(r"(?=.{1,253}$)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}", host):
    parser.error("Nome DNS non valido")
if args.apache.is_unspecified or args.apache.is_multicast or args.apache.version != 4:
    parser.error("Usa l'indirizzo IPv4 della macchina Apache")
net = ipaddress.ip_network(args.net)
if net.version != 4 or net.prefixlen != 24 or not any(net.subnet_of(ipaddress.ip_network(s))
        for s in ("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16")) or args.apache in net:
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
certs.mkdir(exist_ok=True)
rendered.mkdir(exist_ok=True)
fresh = not env.exists()
if fresh:
    if args.renew or any(certs.iterdir()):
        parser.error("Profilo incompleto. Ripristina la configurazione esistente da backup.")
    pfx_password = secrets.token_hex(24)
    ssl("genrsa", "-out", ca_key, "3072")
    ssl("req", "-new", "-x509", "-days", "3650", "-subj", "/CN=MoscoGame Internal CA",
        "-addext", "basicConstraints=critical,CA:TRUE,pathlen:0",
        "-addext", "keyUsage=critical,keyCertSign,cRLSign", "-key", ca_key, "-out", ca)
    with env.open("x") as f:
        f.write(f"GAME_HOST={host}\nMOSCO_NET={str(net.network_address).rsplit('.',1)[0]}\n"
                f"DB_PASSWORD={secrets.token_hex(24)}\nDB_ADMIN_PASSWORD={secrets.token_hex(24)}\n"
                f"PFX_PASSWORD={pfx_password}\n")
else:
    config = dict(line.split("=", 1) for line in env.read_text().splitlines()
                  if "=" in line and not line.startswith("#"))
    if config.get("GAME_HOST") != host or not ca.is_file():
        parser.error("Profilo esistente diverso o CA assente. Controlla .env e certs.")
    pfx_password = config["PFX_PASSWORD"]
if fresh or args.renew:
    ssl("x509", "-in", ca, "-noout", "-checkend", str(366*86400))
    with tempfile.TemporaryDirectory(dir=certs) as td:
        tmp = Path(td)
        issue("ingress", "moscogame-ingress.internal", tmp)
        issue("app", "moscogame-app.internal", tmp)
        os.environ["PFX_PASSWORD"] = pfx_password
        ssl("pkcs12", "-export", "-out", tmp / "game.pfx", "-inkey", tmp / "app.key",
            "-in", tmp / "app.pem", "-passout", "env:PFX_PASSWORD")
        # Encrypted file, bind mounted read-only for the unprivileged application.
        (tmp / "game.pfx").chmod(0o644)
        for file in ("ingress.pem", "ingress.key", "game.pfx"):
            (tmp / file).replace(certs / file)

for service in ("apache", "nginx"):
    content = Path(service + ".conf.in").read_text()
    content = content.replace("@HOST@", host).replace("@APACHE@", str(args.apache))
    content = content.replace("@ACCESS@", "all granted" if args.internet else "ip " + " ".join(str(s) for s in players))
    (rendered / (service + ".conf")).write_text(content)
print("File pronti in deploy/rendered. Nessun servizio è stato modificato.")
