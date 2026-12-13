#!/usr/bin/env bash
# Passive analysis of the browser smoke test on the disposable local instance.
set -euo pipefail
cd "$(dirname "$0")/.."
: "${ZAP_HOME:?Set ZAP_HOME to the ZAP installation directory}"
tmp=$(mktemp -d)
key=$(openssl rand -hex 32)
export NO_PROXY=127.0.0.1,localhost no_proxy=127.0.0.1,localhost
export MOSCO_ZAP=1
"$ZAP_HOME/zap.sh" -daemon -host 127.0.0.1 -port 8899 -dir "$tmp/profile" \
    -config api.key="$key" -config autoupdate.checkOnStart=false \
    -config autoupdate.downloadNewRelease=false -config autoupdate.installAddonUpdates=false \
    -config autoupdate.installScannerRules=false >"$tmp/start.log" 2>&1 &
zap=$!
api() { curl --fail --silent --max-time 6 -H "X-ZAP-API-Key: $key" "http://127.0.0.1:8899/JSON/$1"; }
finish() {
  api 'core/action/shutdown/' >/dev/null || kill "$zap" 2>/dev/null || true
  wait "$zap" || true
  rm -rf "$tmp"
}
trap finish EXIT
for _ in {1..90}; do
  if api 'core/view/version/' >/dev/null; then break; fi
  if ! kill -0 "$zap" 2>/dev/null; then break; fi
  sleep 1
done
if ! api 'core/view/version/'; then
  tail -15 "$tmp/start.log" | sed "s/$key/[redacted]/g"
  exit 1
fi
echo
node tests/browser/smoke.cjs
for _ in {1..40}; do
  count=$(api 'pscan/view/recordsToScan/' | python3 -c 'import json,sys; print(json.load(sys.stdin)["recordsToScan"])')
  [[ "$count" == 0 ]] && break
  sleep 1
done
[[ "$count" == 0 ]]
api 'core/view/urls/' | python3 -c '
import sys,json
urls = json.load(sys.stdin)["urls"]
if not any(url.startswith("https://localhost:8443/api/rooms/") and "/moves" in url for url in urls):
    sys.exit("No authenticated game moves recorded")
print("Local authenticated traffic verified.")'
api 'alert/view/alerts/?baseurl=https%3A%2F%2Flocalhost%3A8443' | python3 -c '
import json,sys,collections
alerts=json.load(sys.stdin)["alerts"]
for (level,name),count in sorted(collections.Counter((a["risk"],a["name"]) for a in alerts).items()):
    print(level, count, name)
print(len(alerts), "passive observations")
if any(a["risk"]=="High" for a in alerts): sys.exit(1)'
