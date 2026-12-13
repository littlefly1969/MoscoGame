#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ -e .env || -e certs/game.pfx ]]; then
    echo "Configurazione esistente, nessun file sovrascritto." >&2
    exit 1
fi
umask 077
mkdir -p certs
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
export PFX_PASSWORD="$(openssl rand -hex 24)"
openssl req -x509 -newkey rsa:3072 -nodes -days 30 -subj /CN=localhost \
    -addext "subjectAltName=DNS:localhost,IP:127.0.0.1" \
    -keyout "$tmp/key" -out certs/localhost.pem 2>/dev/null
openssl pkcs12 -export -out certs/game.pfx -inkey "$tmp/key" -in certs/localhost.pem -passout env:PFX_PASSWORD
# Only the encrypted bundle must also be readable by the container's non-root user.
chmod 644 certs/game.pfx
printf 'DB_ADMIN_PASSWORD=%s\nDB_PASSWORD=%s\nPFX_PASSWORD=%s\n' "$(openssl rand -hex 24)" "$(openssl rand -hex 24)" "$PFX_PASSWORD" > .env
echo 'Profilo HTTPS locale pronto. Avvia docker compose up --build.'
