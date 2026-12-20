#!/usr/bin/env bash
# Usage: bash deploy/run.sh [path/to/moscogame-amd64.tar.gz]
set -euo pipefail
archive=${1:-}
if [[ -n $archive ]]; then archive=$(realpath "$archive"); fi
cd "$(dirname "$0")"
[[ $(uname -m) == x86_64 ]] || { echo 'Questo rilascio richiede Linux AMD64.' >&2; exit 1; }
[[ -s .env && -s version.env ]] || {
    echo 'Occorrono il pacchetto di rilascio e la configurazione preparata con prepare.py.' >&2; exit 1;
}
# The release file contains identifiers only, never shell commands.
image=ghcr.io/littlefly1969/moscogame
revision=$(sed -n 's/^REVISION=//p' version.env)
id=$(sed -n 's/^IMAGE_ID=//p' version.env)
digest=$(sed -n 's/^DIGEST=//p' version.env)
[[ $revision =~ ^[0-9a-f]{40}$ && $id =~ ^sha256:[0-9a-f]{64}$ ]] || exit 2
if [[ -n $archive ]]; then
    checksum=$(sed -n 's/^ARCHIVE_SHA256=//p' version.env)
    [[ $checksum =~ ^[0-9a-f]{64}$ && $(sha256sum "$archive" | cut -d' ' -f1) == "$checksum" ]] ||
        { echo 'Archivio errato o danneggiato.' >&2; exit 2; }
    docker load --input "$archive"
    export MOSCO_IMAGE="$image:sha-$revision"
else
    [[ $digest =~ ^sha256:[0-9a-f]{64}$ ]] || { echo 'Usa il file immagine fornito con il rilascio.' >&2; exit 2; }
    export MOSCO_IMAGE="$image@$digest"
    docker image inspect "$MOSCO_IMAGE" >/dev/null 2>&1 || docker pull "$MOSCO_IMAGE"
fi
[[ $(docker image inspect "$MOSCO_IMAGE" --format '{{.Id}}') == "$id" ]] ||
    { echo 'ID immagine inatteso.' >&2; exit 2; }
docker compose config --quiet
docker compose run --rm --no-deps -T tv-sign
docker compose up --no-build --pull missing -d --wait --wait-timeout 120
host=$(sed -n 's/^GAME_HOST=//p' .env)
probe=(curl --noproxy '*' --fail --silent --show-error --retry 30 --retry-all-errors --retry-delay 1
       --connect-timeout 2 --max-time 5 -H "Host: $host")
if grep -qx 'MOSCO_TRANSPORT=http' .env; then
    "${probe[@]}" -H 'X-Forwarded-Proto: https' -H 'X-Forwarded-For: 127.0.0.1' http://127.0.0.1:8180/health
else
    "${probe[@]}" --resolve moscogame-app.internal:8443:127.0.0.1 --cacert certs/ca.pem https://moscogame-app.internal:8443/health
fi
echo
# Keep plain docker compose logs/ps usable after the first successful startup.
umask 077
tmp=$(mktemp .env.XXXXXX)
trap 'rm -f "$tmp"' EXIT
awk '!/^MOSCO_IMAGE=/ && !/^MOSCO_GOOGLE_IMAGES_AUTHORIZED=/' .env > "$tmp"
printf 'MOSCO_IMAGE=%s\n' "$MOSCO_IMAGE" >> "$tmp"
if (( EUID == 0 )); then chown --reference=.env "$tmp"; fi
mv -f "$tmp" .env
echo "MoscoGame $revision pronto sul loopback. Controlla i due proxy."
