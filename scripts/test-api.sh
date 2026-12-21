#!/usr/bin/env bash
# Requires the Release build and an isolated, disposable PostgreSQL database.
set -euo pipefail
cd "$(dirname "$0")/.."
: "${ConnectionStrings__Postgres:?Use a disposable local PostgreSQL database}"
export ASPNETCORE_URLS=https://127.0.0.1:8443
export MOSCO_CHECKPOINT_NAME="restart-$(openssl rand -hex 7)"
export MOSCO_CHECKPOINT_PASSWORD="$(openssl rand -hex 20)"
export NO_PROXY=localhost,127.0.0.1 no_proxy=localhost,127.0.0.1
tmp=$(mktemp -d)
trap 'if [[ -n "${worker:-}" ]]; then kill "$worker" 2>/dev/null || true; wait "$worker" || true; fi; if [[ -n "${pid:-}" ]]; then kill "$pid" 2>/dev/null || true; wait "$pid" || true; fi; rm -rf "$tmp"' EXIT
export ASPNETCORE_Kestrel__Certificates__Default__Path="$tmp/localhost.pem"
export ASPNETCORE_Kestrel__Certificates__Default__KeyPath="$tmp/localhost.key"
openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj '/CN=localhost' \
  -addext "subjectAltName=DNS:localhost,IP:127.0.0.1" \
  -keyout "$tmp/localhost.key" -out "$tmp/localhost.pem" 2>/dev/null
start_api() {
  (cd src/MoscoGame.Api && exec dotnet bin/Release/net10.0/MoscoGame.Api.dll) >"$tmp/api.log" 2>&1 &
  pid=$!
  for _ in {1..100}; do
    if curl --silent --fail --cacert "$tmp/localhost.pem" https://localhost:8443/health >/dev/null; then return; fi
    sleep .2
  done
  tail -50 "$tmp/api.log"
  exit 1
}
suite() { python3 -B tests/integration/run.py --ca-file "$tmp/localhost.pem" "$@"; }
# The first instance ignores forwarded client addresses. Only the second trusts
# the local test proxy. Use invalid input so the checks cannot create accounts.
check_proxy() {
  python3 -B tests/integration/proxy.py "$tmp/localhost.pem" "$1"
}
dotnet run --no-build -c Release --project tests/MoscoGame.Amazon.Tests
python3 -B tools/plus/test_pair.py
export MOSCO_PLAN_SOCKET="$tmp/plan.sock" MOSCO_PLAN_DATA="$tmp/plans" MOSCO_PLAN_KEY_DIR="$tmp/key"
mkdir -m 700 "$MOSCO_PLAN_DATA" "$MOSCO_PLAN_KEY_DIR"
dotnet tools/plus/bin/Release/net10.0/MoscoGame.Plus.dll serve >"$tmp/worker.log" 2>&1 &
worker=$!
for _ in {1..100}; do if [[ -S "$MOSCO_PLAN_SOCKET" ]]; then break; fi; sleep .1; done
[[ -S "$MOSCO_PLAN_SOCKET" ]] || { cat "$tmp/worker.log"; exit 1; }
export MOSCO_KNOWN_PROXIES='' MOSCO_MORPH_CPUS='' MOSCO_FACES_SOCKET="$tmp/photos-test.sock"
start_api
# Check the complete batch workflow with a fresh account before restart fixtures.
if [[ "${MOSCO_BROWSER_TEST:-0}" == 1 ]]; then node tests/browser/preparation.cjs; fi
# Independent scenarios use different accounts. Report all failures together
# while keeping startup, restart checkpoints and proxy checks fail-fast.
failures=()
scenario() {
  local name=$1
  shift
  if ! "$@"; then
    failures+=("$name")
    printf 'Failed scenario: %s\n' "$name" >&2
  fi
}
if [[ ${GITHUB_ACTIONS:-} == true ]]; then scenario reset bash tests/integration/reset-content.sh; fi
suite
for check in generation_queue queue_review editorial guillotine individual echo guests screens chatlink portraits management labs words_prepare prepared_control song_bulk songbook batches_text decks repeat score_target drawing roster; do
  scenario "$check" python3 -B "tests/integration/$check.py" --ca-file "$tmp/localhost.pem"
done
scenario people python3 -B tests/integration/people.py --ca-file "$tmp/localhost.pem" --mock-photo-socket "$MOSCO_FACES_SOCKET"
unset MOSCO_FACES_SOCKET
python3 -B tests/integration/sketches.py --ca-file "$tmp/localhost.pem" --prepare-restart "$tmp/sketch-test.json"
# With no explicit affinity the scheduler must remain free to choose all three cores.
grep -Fq 'Affinità verificata auto,auto,auto.' "$tmp/api.log"
suite --prepare-checkpoint "$tmp/checkpoint.json"
check_proxy direct
kill -TERM "$pid"
wait "$pid"
unset pid
# Exercise actual affinity on Linux runners with three distinct allowed cores.
MOSCO_MORPH_CPUS=$(python3 - <<'PYCPU'
from pathlib import Path
import os, sys
cores = {}
if sys.platform == 'linux' and sys.byteorder == 'little':
    for cpu in sorted(os.sched_getaffinity(0)):
        if cpu >= 1024: break
        root = Path(f"/sys/devices/system/cpu/cpu{cpu}/topology")
        try:
            key = tuple(int((root / name).read_text()) for name in ("physical_package_id","core_id"))
        except (OSError,ValueError):
            continue
        if min(key) >= 0: cores.setdefault(key,cpu)
        if len(cores)==3:
            print(','.join(map(str,cores.values())))
            break
PYCPU
)
# Invalid affinity must also leave every worker on automatic scheduling.
export MOSCO_MORPH_CPUS=${MOSCO_MORPH_CPUS:-0,0,0}
export MOSCO_KNOWN_PROXIES=127.0.0.1
start_api
suite --verify-checkpoint "$tmp/checkpoint.json"
python3 -B tests/integration/sketches.py --ca-file "$tmp/localhost.pem" --verify-restart "$tmp/sketch-test.json"
python3 -B tests/integration/concurrency.py --ca-file "$tmp/localhost.pem"
if [[ "${MOSCO_BROWSER_TEST:-0}" == 1 ]]; then
  for check in tv smoke board words drawing organizer song profile morph-archive people sketches labs wake; do
    scenario "browser/$check" node "tests/browser/$check.cjs"
  done
fi
check_proxy trusted
expected=$MOSCO_MORPH_CPUS
if [[ $expected == 0,0,0 ]]; then expected=auto,auto,auto; fi
python3 -B tests/integration/portraits.py --ca-file "$tmp/localhost.pem"
grep -Fq "Affinità verificata $expected." "$tmp/api.log"
if (( ${#failures[@]} )); then
  printf 'Failed scenarios: %s\n' "${failures[*]}" >&2
  exit 1
fi
