#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
umask 077
if [[ $# == 0 ]]; then
    if [[ -e .env || -e certs/game.pfx || -e certs/localhost.pem ]]; then
        echo 'Configurazione esistente. Per localhost usa --renew-cert.' >&2
        exit 1
    fi
    PFX_PASSWORD=$(openssl rand -hex 24)
elif [[ $# == 1 && $1 == --renew-cert ]]; then
    # Parse only the generated password. Never execute .env as a shell script.
    [[ -f .env && -f certs/localhost.pem && -f certs/game.pfx ]] || {
        echo 'Profilo localhost incompleto.' >&2
        exit 1
    }
    PFX_PASSWORD=$(sed -n 's/^PFX_PASSWORD=//p' .env | tr -d '\r')
    if [[ ! $PFX_PASSWORD =~ ^[[:xdigit:]]{48}$ ]] ||
        grep -Eq '^GAME_HOST=.+$' .env; then
        echo 'Il rinnovo automatico è riservato al profilo locale generato.' >&2
        exit 1
    fi
else
    echo 'Uso: bash scripts/prepare-local.sh [--renew-cert]' >&2
    exit 2
fi
export PFX_PASSWORD
mkdir -p certs
tmp=$(mktemp -d certs/.renew.XXXXXXXX)
trap 'rm -rf "$tmp"' EXIT
if [[ $# == 1 ]]; then
    openssl pkcs12 -in certs/game.pfx -passin env:PFX_PASSWORD -clcerts -nokeys |
        openssl x509 -out "$tmp/old.pem"
    cmp -s certs/localhost.pem "$tmp/old.pem" &&
        openssl x509 -in "$tmp/old.pem" -noout -checkhost localhost | grep -q 'does match' || {
            echo 'Il PFX non corrisponde al certificato locale. Rinnovo annullato.' >&2
            exit 1
        }
fi
openssl req -x509 -newkey rsa:3072 -nodes -days 30 -subj /CN=localhost \
    -addext "subjectAltName=DNS:localhost,IP:127.0.0.1" \
    -keyout "$tmp/key" -out "$tmp/localhost.pem" 2>/dev/null
openssl pkcs12 -export -out "$tmp/game.pfx" -inkey "$tmp/key" -in "$tmp/localhost.pem" -passout env:PFX_PASSWORD
chmod 644 "$tmp/game.pfx"
if [[ $# == 0 ]]; then
    printf 'DB_ADMIN_PASSWORD=%s\nDB_PASSWORD=%s\nPFX_PASSWORD=%s\n' "$(openssl rand -hex 24)" "$(openssl rand -hex 24)" "$PFX_PASSWORD" > .env
fi
mv "$tmp/game.pfx" certs/game.pfx
mv "$tmp/localhost.pem" certs/localhost.pem
echo 'Certificato pronto. Autorizza certs/localhost.pem e ricrea il servizio game.'
