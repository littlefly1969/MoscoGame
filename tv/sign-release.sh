#!/usr/bin/env bash
# Runs offline as the unprivileged application user, only at deployment.
set -euo pipefail
umask 077
cd /opt/mosco-tv
public=/var/lib/mosco-tv
private=/var/lib/mosco-tv-key
if [[ ! -s host || "$GAME_HOST" != "$(cat host)" ]]; then
    echo "APK TV non previsto per questo dominio."
    exit 0
fi
version=$(cat version.txt)
[[ $version =~ ^[1-9][0-9]{0,9}$ && -s tv.apk ]]
exec 9<"$private"
flock -n 9 || { echo "Firma TV già in corso." >&2; exit 1; }
key="$private/signing"
stage=$(mktemp -d "$public/.prepare.XXXXXXXX")
trap 'rm -rf -- "$stage"' EXIT

# Never silently rotate if a deployment has already published an APK.
if [[ ! -e $key ]]; then
    if [[ -e $public/tv.apk || -e $public/tv.txt || -e $public/certificate ]]; then
        echo "Chiave TV assente. Ripristina il volume tv-key prima di aggiornare." >&2
        exit 1
    fi
    init=$(mktemp -d "$private/.create.XXXXXXXX")
    python3 -c 'import secrets; print(secrets.token_hex(32))' > "$init/password"
    keytool -genkeypair -noprompt -alias tv -keystore "$init/tv.p12" -storetype PKCS12 \
        -storepass:file "$init/password" -keyalg RSA -keysize 3072 -validity 12000 \
        -dname 'CN=MoscoGame TV'
    mv -T "$init" "$key"
fi
apksigner sign --ks "$key/tv.p12" --ks-type PKCS12 --ks-key-alias tv \
    --ks-pass "file:$key/password" --v4-signing-enabled false --out "$stage/tv.apk" tv.apk
apksigner verify --print-certs "$stage/tv.apk" > "$stage/verify"
sed -n 's/^Signer #1 certificate SHA-256 digest: //p' "$stage/verify" > "$stage/certificate"
grep -Eq '^[0-9a-f]{64}$' "$stage/certificate"
if [[ -f $public/certificate ]]; then
    cmp -s "$public/certificate" "$stage/certificate" || {
        echo "Certificato TV cambiato. Pubblicazione annullata." >&2
        exit 1
    }
fi
printf '%s %s\n' "$version" "$(sha256sum "$stage/tv.apk" | cut -d' ' -f1)" > "$stage/tv.txt"
for file in certificate tv.apk tv.txt; do mv -fT "$stage/$file" "$public/$file"; done
echo "MoscoGame TV · versione $version disponibile su https://$GAME_HOST/tv.apk"
