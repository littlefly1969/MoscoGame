#!/usr/bin/env bash
# Install once on the Ubuntu host. No Git checkout or GitHub token required.
set -Eeuo pipefail
umask 077
die() { echo "STOP - $*" >&2; exit 1; }
[[ $# == 0 || ( $# == 1 && ${1:-} == --verifica ) ]] || die 'Uso: bash aggiorna.sh [--verifica]'
[[ $(uname -s) == Linux && $(uname -m) == x86_64 ]] || die 'Serve Linux amd64.'
for tool in docker curl python3 flock; do command -v "$tool" >/dev/null || die "Manca $tool."; done
[[ ${DOCKER_HOST:-unix://} == unix://* &&
   $(docker context inspect --format '{{(index .Endpoints "docker").Host}}') == unix://* ]] ||
    die 'Usa Docker locale sul server MoscoGame.'
docker compose version >/dev/null
service_id() {
    docker ps --filter label=com.docker.compose.project=moscogame-server \
        --filter "label=com.docker.compose.service=$1" --format '{{.ID}}'
}
db=$(service_id database)
[[ $db =~ ^[0-9a-f]{12,64}$ ]] || die 'Serve un solo database MoscoGame in esecuzione.'
workdir=$(docker inspect -f '{{index .Config.Labels "com.docker.compose.project.working_dir"}}' "$db")
[[ $workdir == /*/deploy && -d $workdir && ! -L $workdir ]] || die 'Cartella deploy non riconosciuta.'
cd -P -- "$workdir/.."
for file in deploy/{.env,version.env,compose.yaml} scripts/init-postgres.sql; do
    [[ -s $file && ! -L $file ]] || die "Installazione incompleta: $file"
done
# Separate from the release installer, which locks the deploy directory.
exec 8<.
flock -n 8 || die 'Un altro aggiornamento è in corso.'
installed=$(sed -n 's/^REVISION=//p' deploy/version.env)
[[ $installed =~ ^[0-9a-f]{40}$ ]] || die 'Versione installata non riconosciuta.'
echo "Installazione: $PWD"
echo "Versione installata: ${installed:0:7}"

# Public Actions metadata only. Never source the deployment environment, use a
# floating tag, or execute text returned by the API.
release=$(python3 -I - "$installed" <<'PY'
import json, re, subprocess, sys
repo = "littlefly1969/MoscoGame"
def stop(message):
    sys.exit("STOP - " + message)

def github(path):
    try:
        raw = subprocess.check_output([
            "curl", "--disable", "--fail", "--silent", "--show-error", "--retry", "2",
            "--connect-timeout", "6", "--max-time", "25", "--proto", "=https",
            "-H", "Accept: application/vnd.github+json",
            "https://api.github.com/repos/" + repo + "/" + path])
        return json.loads(raw)
    except (subprocess.CalledProcessError, ValueError):
        stop("GitHub non raggiungibile o limite API raggiunto. Riprova più tardi.")

def select():
    runs = github("actions/runs?branch=main&event=push&status=success&per_page=30")["workflow_runs"]
    runs = [r for r in runs if r["path"] == ".github/workflows/verify.yml"
            and r["head_branch"] == "main" and r["event"] == "push"
            and r["status"] == "completed" and r["conclusion"] == "success"
            and r["head_repository"]["full_name"] == repo]
    for run in sorted(runs, key=lambda r: int(r["run_number"]), reverse=True)[:5]:
        sha = run["head_sha"]
        if not re.fullmatch("[0-9a-f]{40}", sha):
            stop("Revisione GitHub non valida.")
        jobs = github("actions/runs/%d/jobs?per_page=100" % int(run["id"]))["jobs"]
        done = {j["name"]: j for j in jobs if j["head_sha"] == sha and j["run_id"] == run["id"]
                and j["status"] == "completed" and j["conclusion"] == "success"}
        if not {"platform", "tv", "controller", "echo", "publish"} <= done.keys():
            continue
        records = [s["name"] for s in done["publish"]["steps"]
                   if s["conclusion"] == "success" and s["name"].startswith("MoscoGame release ")]
        if len(records) == 1:
            match = re.fullmatch(r"MoscoGame release (sha256:[0-9a-f]{64}) (sha256:[0-9a-f]{64})", records[0])
            if match:
                return sha, *match.groups()
        # GitHub can leave the step name template unexpanded. Public artifact
        # names also carry the receipt, without downloading or unpacking an archive.
        artifacts = github("actions/runs/%d/artifacts" % int(run["id"]))["artifacts"]
        names = [a["name"] for a in artifacts if not a["expired"] and a["name"].startswith("mosco-release-")]
        if len(names) == 1:
            match = re.fullmatch(r"mosco-release-([0-9a-f]{64})-([0-9a-f]{64})", names[0])
            if match:
                return sha, "sha256:" + match[1], "sha256:" + match[2]
        stop("Identificativo immagine assente o non valido. Nessuna modifica.")
    stop("Nessuna pubblicazione completa su main.")

try:
    sha, digest, image_id = select()
    current = sys.argv[1]
    if sha != current:
        comparison = github("compare/" + current + "..." + sha + "?per_page=1")
        if comparison["status"] != "ahead":
            stop("Il rilascio non è successivo alla versione installata. Ritorno indietro bloccato.")
        if github("compare/" + sha + "...main?per_page=1")["status"] not in ("identical", "ahead"):
            stop("Questo rilascio non appartiene più a main.")
    print(sha, digest, image_id)
except (TypeError, KeyError, ValueError, AttributeError):
    stop("Risposta GitHub non valida. Nessuna modifica.")
PY
)
read -r revision digest expected_id <<< "$release"
[[ $revision =~ ^[0-9a-f]{40}$ && $digest =~ ^sha256:[0-9a-f]{64}$ &&
   $expected_id =~ ^sha256:[0-9a-f]{64}$ ]] || die 'Identificativi non validi.'
image="ghcr.io/littlefly1969/moscogame@$digest"
echo "Ultima versione pubblicata: ${revision:0:7}"
running_id() {
    local game
    game=$(service_id game) || return 1
    [[ $game =~ ^[0-9a-f]{12,64}$ ]] || return 1
    docker inspect --format '{{.Image}}' "$game"
}
if [[ $installed == "$revision" ]]; then
    local_id=$(sed -n 's/^IMAGE_ID=//p' deploy/version.env)
    [[ $local_id =~ ^sha256:[0-9a-f]{64}$ && $(running_id) == "$local_id" &&
       $expected_id == "$local_id" ]] ||
        die 'Versione registrata ma gioco fermo o immagine diversa. Controlla i servizi Docker.'
    echo 'MoscoGame è già aggiornato. Nessun servizio riavviato.'
    exit 0
fi
echo 'Aggiornamento disponibile.'
if [[ ${1:-} == --verifica ]]; then
    echo 'Sola verifica. Nessuna modifica eseguita.'
    exit 0
fi

echo "Scarico l’immagine verificata per ${revision:0:7}."
docker pull "$image"
id=$(docker image inspect --format '{{.Id}}' "$image")
[[ $id =~ ^sha256:[0-9a-f]{64}$ && $id == "$expected_id" ]] ||
    die 'Immagine diversa da quella verificata. Aggiornamento interrotto.'
stage=$(mktemp -d)
container=''
cleanup() {
    if [[ -n $container ]]; then docker rm "$container" >/dev/null 2>&1 || true; fi
    rm -rf -- "$stage"
}
trap cleanup EXIT
container=$(docker create "$image")
docker cp "$container:/opt/mosco-deploy/." "$stage/"
docker rm "$container" >/dev/null
container=''
[[ -s $stage/upgrade.sh && ! -L $stage/upgrade.sh ]] || die 'Programma di aggiornamento mancante.'
bash -n "$stage/upgrade.sh"
grep -Fxq "REVISION=$installed" deploy/version.env || die 'Versione cambiata durante il download. Riprova.'
# The installer in the verified image manages Compose, health, TV and active Echo profiles.
bash "$stage/upgrade.sh" "$image" "$revision"
grep -Fxq "REVISION=$revision" deploy/version.env && grep -Fxq "MOSCO_IMAGE=$image" deploy/.env &&
    [[ $(running_id) == "$id" ]] || die 'Controllo finale del server non riuscito.'
echo "Versione attiva verificata: ${revision:0:7}."
