#!/usr/bin/env bash
# Run the copy extracted from the pinned image, in the existing installation.
set -Eeuo pipefail
umask 077
die() { echo "STOP - $*" >&2; exit 1; }
image=${1:-}
revision=${2:-}
[[ $image =~ ^ghcr.io/littlefly1969/moscogame@sha256:[0-9a-f]{64}$ && $revision =~ ^[0-9a-f]{40}$ ]] || die 'Rilascio non valido.'
[[ $(uname -m) == x86_64 && -s deploy/.env && -s deploy/compose.yaml && -s scripts/init-postgres.sql ]] ||
    die 'Serve una installazione esistente su Linux AMD64.'
[[ ! -L deploy && ! -L deploy/.env ]] || die 'Percorso di installazione non standard.'
exec 9<deploy
flock -n 9 || die 'Aggiornamento già in corso.'
src=$(cd "$(dirname "$0")" && pwd -P)
image_id=$(docker image inspect --format '{{.Id}}' "$image")
[[ $image_id =~ ^sha256:[0-9a-f]{64}$ ]] || die 'Immagine assente.'
# Validate the new Compose definition against the existing environment before writing.
files=(compose.yaml transport-http.yaml transport-tls.yaml run.sh echo.sh echo-native.sh reset-content.sh reset-content.sql)
for file in "${files[@]}"; do
    [[ -s $src/$file && ! -L $src/$file ]] || die "File di rilascio mancante: $file"
done
unset MOSCO_ECHO_IMAGE MOSCO_ECHO_KEY_DIR MOSCO_IMAGE
(cd deploy && MOSCO_IMAGE="$image" docker compose --env-file .env -f "$src/compose.yaml" config --quiet)

# Restart only managed services already running. A login or a one-off select
# container carries the same label, so require the canonical service name too.
declare -a names=() profiles=() engines=() roots=()
for engine in '' -native; do
    label="it.littlefly.mosco.echo$engine"
    running=$(docker ps --filter "label=$label" --format '{{.Names}}')
    while IFS= read -r name; do
        [[ -n $name ]] || continue
        profile=$(docker inspect --format "{{index .Config.Labels \"$label\"}}" "$name")
        [[ $profile =~ ^[a-z][a-z0-9-]{0,30}$ && $name == "moscogame-echo$engine-$profile" ]] || continue
        data=$(docker inspect --format '{{range .Mounts}}{{if eq .Destination "/var/lib/echo-profile"}}{{.Name}}{{end}}{{end}}' "$name")
        key=$(docker inspect --format '{{range .Mounts}}{{if eq .Destination "/var/lib/echo-key"}}{{.Type}}:{{if eq .Type "volume"}}{{.Name}}{{else}}{{.Source}}{{end}}{{end}}{{end}}' "$name")
        [[ $data == "$name-profile" ]] || die "Volume profilo inatteso per $name"
        root=''
        if [[ $engine == -native && $key == bind:/*/"$profile" ]]; then
            root=${key#bind:}
            root=${root%/*}
            [[ -d $root/$profile ]] || die "Directory chiave mancante per $name"
        elif [[ $key != "volume:$name-key" ]]; then
            die "Volume chiave inatteso per $name"
        fi
        names+=("$name"); profiles+=("$profile"); engines+=("$engine"); roots+=("$root")
    done <<< "$running"
done

# Stage files beside their destinations so each rename is atomic. Leave .env,
# certificates, secrets, the database and application volumes in place.
stage=$(mktemp -d deploy/.upgrade.XXXXXXXX)
trap 'rm -rf -- "$stage"' EXIT
printf 'REVISION=%s\nIMAGE_ID=%s\nDIGEST=%s\n' "$revision" "$image_id" "${image#*@}" > "$stage/version.env"
for file in "${files[@]}"; do install -m 0644 "$src/$file" "$stage/$file"; done
for file in "${files[@]}" version.env; do
    if (( EUID == 0 )); then chown --reference=deploy/.env "$stage/$file"; fi
    mv -fT "$stage/$file" "deploy/$file"
done
bash deploy/run.sh
(cd deploy && docker compose ps)

failed=0
for i in "${!names[@]}"; do
    echo "Aggiorno ${names[i]}"
    MOSCO_ECHO_KEY_DIR="${roots[i]}" bash "deploy/echo${engines[i]}.sh" start "${profiles[i]}" || failed=1
done
if (( ${#names[@]} )); then sleep 5; fi
for name in "${names[@]}"; do
    state=$(docker inspect --format '{{.Image}} {{.State.Status}} {{.RestartCount}}' "$name") || state=missing
    if [[ $state != "$image_id running 0" ]]; then
        echo "Controlla il connettore $name" >&2
        failed=1
    fi
done
(( failed == 0 )) || die 'Gioco aggiornato, verifica i connettori segnalati.'
echo "MoscoGame ${revision:0:7} aggiornato. Connettori Alexa riavviati: ${#names[@]}"
