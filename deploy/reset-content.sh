#!/usr/bin/env bash
# Manual only. With no arguments this always runs a read-only inventory.
set -euo pipefail
umask 077
die() { echo "STOP - $*" >&2; exit 1; }
confirmation=''
if (( $# )); then
    [[ $# == 3 && $1 == --apply && $2 == CANCELLA-CONTENUTI && $3 == /* ]] ||
        die 'Uso: bash deploy/reset-content.sh [--apply CANCELLA-CONTENUTI /directory/backup]'
    confirmation=$2
    backup_root=$(realpath -e -- "$3")
    [[ -d $backup_root && -O $backup_root && -w $backup_root ]] ||
        die 'Scegli una directory di backup scrivibile di tua proprietà.'
fi
cd "$(dirname "$0")"
for file in .env compose.yaml reset-content.sql; do
    [[ -s $file && ! -L $file ]] || die "File assente o non standard: $file"
done
exec 9<.
flock -n 9 || die 'Aggiornamento o altra pulizia in corso.'
# Pin the existing local deployment. Never create or restart any service.
[[ ${DOCKER_HOST:-unix://} == unix://* &&
   $(docker context inspect --format '{{(index .Endpoints "docker").Host}}') == unix://* ]] ||
    die 'Usa il Docker locale del server.'
compose=(docker compose --env-file .env -f compose.yaml -p moscogame-server)
db=$("${compose[@]}" ps -q database)
[[ $db =~ ^[0-9a-f]{12,64}$ &&
   $(docker inspect -f '{{index .Config.Labels "com.docker.compose.project.working_dir"}}' "$db") == "$(pwd -P)" ]] ||
    die 'Database in esecuzione non trovato in questa installazione.'
echo "Installazione $(pwd -P) · database ${db:0:12}"
if [[ -n $confirmation ]]; then
    game=$("${compose[@]}" ps -aq game)
    [[ $game =~ ^[0-9a-f]{12,64}$ && $(docker inspect -f '{{.State.Status}}' "$game") == exited ]] ||
        die 'Ferma il solo servizio game prima di procedere.'
    dir=$(mktemp -d "$backup_root/mosco-$(date -u +%Y%m%dT%H%M%SZ).XXXXXXXX")
    docker exec "$db" pg_dump -U postgres -d mosco -Fc > "$dir/backup.partial"
    [[ -s $dir/backup.partial ]] || die 'Backup vuoto.'
    docker exec -i "$db" pg_restore --file=/dev/null < "$dir/backup.partial"
    mv "$dir/backup.partial" "$dir/mosco.dump"
    echo "Backup privato verificato in $dir/mosco.dump"
else
    echo 'Anteprima in sola lettura per tutti gli account.'
fi
docker exec -i "$db" psql -X -q -U mosco -d mosco -v ON_ERROR_STOP=1 \
    -v confirmation="$confirmation" < reset-content.sql
