#!/usr/bin/env bash
# Requires the Release build and an isolated, disposable PostgreSQL database.
set -euo pipefail
cd "$(dirname "$0")/.."
: "${ConnectionStrings__Postgres:?Use a disposable local PostgreSQL database}"
export ASPNETCORE_URLS=https://127.0.0.1:8443
export MOSCO_AI_ENABLED=false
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
python3 -B tools/plus/test_pair.py
export MOSCO_PLAN_SOCKET="$tmp/plan.sock" MOSCO_PLAN_DATA="$tmp/plans" MOSCO_PLAN_KEY_DIR="$tmp/key"
mkdir -m 700 "$MOSCO_PLAN_DATA" "$MOSCO_PLAN_KEY_DIR"
dotnet tools/plus/bin/Release/net10.0/MoscoGame.Plus.dll serve >"$tmp/worker.log" 2>&1 &
worker=$!
for _ in {1..100}; do if [[ -S "$MOSCO_PLAN_SOCKET" ]]; then break; fi; sleep .1; done
[[ -S "$MOSCO_PLAN_SOCKET" ]] || { cat "$tmp/worker.log"; exit 1; }
export MOSCO_KNOWN_PROXIES=''
start_api
suite
for check in echo guests screens chatlink song portraits people management; do
  python3 -B "tests/integration/$check.py" --ca-file "$tmp/localhost.pem"
done
# Check the actual per-thread affinity against the CPUs permitted to this Linux runner.
python3 - "$tmp/api.log" <<'PY'
import os, re, sys
if sys.platform == 'linux' and sys.byteorder == 'little':
    allowed = sorted(os.sched_getaffinity(0))
    if allowed and max(allowed) < 1024:
        order = [cpu for cpu in (0, 2, 4) if cpu in allowed]
        expected = (order + [cpu for cpu in allowed if cpu not in order] + ['auto'] * 3)[:3]
        with open(sys.argv[1]) as log:
            actual = re.findall(r'Affinità verificata ([0-9a-z,]+)\.', log.read())
        assert actual and set(actual) == {','.join(map(str, expected))}, (expected, actual)
        print('OK: Morphing CPU', actual[0], 'on', len(actual), 'renders')
PY
suite --prepare-checkpoint "$tmp/checkpoint.json"
check_proxy direct
kill -TERM "$pid"
wait "$pid"
unset pid
export MOSCO_KNOWN_PROXIES=127.0.0.1
start_api
suite --verify-checkpoint "$tmp/checkpoint.json"
python3 -B tests/integration/concurrency.py --ca-file "$tmp/localhost.pem"
if [[ "${MOSCO_BROWSER_TEST:-0}" == 1 ]]; then
  node tests/browser/smoke.cjs
  node tests/browser/board.cjs
  node tests/browser/song.cjs
  node tests/browser/profile.cjs
  node tests/browser/people.cjs
fi
check_proxy trusted
