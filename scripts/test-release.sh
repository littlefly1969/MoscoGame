#!/usr/bin/env bash
# Run only on an isolated CI runner. All certificates and proxy addresses are test fixtures.
set -euo pipefail
cd "$(dirname "$0")/.."
tmp=$(mktemp -d)
cleanup() {
    if [[ $? != 0 ]]; then
        (cd deploy && MOSCO_IMAGE="$image" docker compose logs --tail 20 game ai) || true
        docker logs mosco-ci-apache 2>&1 | tail -45 || true
        docker logs mosco-ci-nginx 2>&1 | tail -15 || true
    fi
    docker rm -f mosco-ci-apache mosco-ci-nginx >/dev/null 2>&1 || true
    (cd deploy && MOSCO_IMAGE="$image" docker compose down) || true
    rm -rf "$tmp"
}
trap cleanup EXIT
image="ghcr.io/littlefly1969/moscogame:sha-$GITHUB_SHA"
archive="$RUNNER_TEMP/moscogame-amd64.tar.gz"
docker tag moscogame-game "$image"
docker save "$image" | gzip -1 > "$archive"
printf 'REVISION=%s\nIMAGE_ID=%s\nARCHIVE_SHA256=%s\n' "$GITHUB_SHA" \
    "$(docker image inspect "$image" --format '{{.Id}}')" "$(sha256sum "$archive" | cut -d' ' -f1)" > deploy/version.env
docker image rm "$image"
# Existing installations retain the fully encrypted configuration.
mkdir "$tmp/legacy"
cp deploy/{prepare.py,*.in,*.yaml} "$tmp/legacy/"
config=(python3 "$tmp/legacy/prepare.py" --host game.test --apache 127.0.0.1 --internet)
"${config[@]}"
sha256sum "$tmp/legacy/.env" "$tmp/legacy/certs/ca.pem" > "$tmp/check"
"${config[@]}" --renew
sha256sum -c "$tmp/check"
(cd "$tmp/legacy" && MOSCO_IMAGE="$image" docker compose config --quiet)
grep -q 'SSLProxyVerify require' "$tmp/legacy/rendered/apache.conf"
grep -q 'proxy_ssl_verify on' "$tmp/legacy/rendered/nginx.conf"

# Start from a clean HTTP profile. The public TLS key stays at the edge.
config=(python3 deploy/prepare.py --host game.test --apache 127.0.0.1 --nginx 127.0.0.1 --internet)
"${config[@]}"
sha256sum deploy/.env > "$tmp/credentials"
"${config[@]}"
sha256sum -c "$tmp/credentials"
test ! -e deploy/certs
bash deploy/run.sh "$archive"
# Real Compose discovery and no-op against the deployed image. Only the public
# release registry is simulated, since this commit has not been published yet.
mkdir "$tmp/metadata"
cat > "$tmp/metadata/curl" <<'STUB'
#!/usr/bin/env bash
case "${!#}" in
    */actions/runs\?*) cat "$META/runs" ;;
    */actions/runs/10/jobs\?*) cat "$META/jobs" ;;
    *) exit 92 ;;
esac
STUB
chmod 700 "$tmp/metadata/curl"
python3 - "$tmp/metadata" <<'PYMETA'
import json, sys
from pathlib import Path
out = Path(sys.argv[1])
env = dict(line.split("=", 1) for line in Path("deploy/version.env").read_text().splitlines())
run = dict(id=10, path=".github/workflows/verify.yml", head_branch="main", event="push",
           status="completed", conclusion="success", head_sha=env["REVISION"], run_number=10,
           head_repository={"full_name": "littlefly1969/MoscoGame"})
jobs = [dict(name=name, run_id=10, head_sha=env["REVISION"], status="completed", conclusion="success", steps=[])
        for name in ("platform", "tv", "controller", "echo", "publish")]
jobs[-1]["steps"].append(dict(name="MoscoGame release sha256:" + "1"*64 + " " + env["IMAGE_ID"], conclusion="success"))
(out/"runs").write_text(json.dumps({"workflow_runs": [run]}))
(out/"jobs").write_text(json.dumps({"jobs": jobs}))
PYMETA
META="$tmp/metadata" PATH="$tmp/metadata:$PATH" bash deploy/aggiorna.sh --verifica | grep 'già aggiornato'
# game.test is deliberately different from the origin built into the release.
# Publish into the disposable volume and prove two runs use one signing identity.
(cd deploy && docker compose exec -T game sh -ec '
    test ! -f /var/lib/mosco-tv/tv.apk
    test ! -d /var/lib/mosco-tv-key/signing')
tv_host=$(cat tv/release/host)
for attempt in 1 2; do
    (cd deploy && docker compose run --rm --no-deps -T -e "GAME_HOST=$tv_host" tv-sign)
    (cd deploy && docker compose exec -T game cat /var/lib/mosco-tv/certificate) > "$tmp/cert$attempt"
done
cmp "$tmp/cert1" "$tmp/cert2"
if docker run --rm --network none --entrypoint bash -v moscogame-server_tv-public:/var/lib/mosco-tv \
    -e "GAME_HOST=$tv_host" "$image" /opt/mosco-tv/sign-release.sh; then
    echo "Missing signing key was silently replaced." >&2
    exit 1
fi
# Exercise the read-only inventory against the disposable deployment with the game running.
bash deploy/reset-content.sh
# SSH upgrades must be possible from the tested image alone. No .env,
# key material or generated files may be part of the deploy directory.
container=$(docker create "$image")
docker cp "$container:/opt/mosco-deploy" "$tmp/bundle"
docker rm "$container" >/dev/null
files=(compose.yaml transport-http.yaml transport-tls.yaml run.sh echo.sh echo-native.sh upgrade.sh reset-content.sh reset-content.sql)
[[ $(find "$tmp/bundle" -mindepth 1 | wc -l) == "${#files[@]}" ]]
for file in "${files[@]}"; do cmp "deploy/$file" "$tmp/bundle/$file"; done
bash -n "$tmp/bundle/upgrade.sh"
bash -n deploy/echo.sh
docker run --rm --read-only --tmpfs /tmp -w /echo --entrypoint node "$image" --check server.mjs
docker run --rm --read-only --tmpfs /tmp -w /echo --entrypoint node "$image" --input-type=module -e '
import {storage} from "./transport.mjs";
const vault=storage("/tmp","/tmp");
vault.save({device:"test"});
if(vault.read().device!=="test") process.exit(1);
vault.erase();'
(cd deploy && docker compose exec -T faces sh -ec 'test ! -e /opt/chromium && test ! -e /opt/faces/node_modules')
(cd deploy && docker compose exec -T game sh -ec 'test -S "$MOSCO_PLAN_SOCKET"; test -S "$MOSCO_FACES_SOCKET"')
# Kestrel must never treat an unmarked HTTP request as an HTTPS session.
for scheme in '' http 'http, https'; do
    code=$(curl --noproxy '*' -s -o /dev/null -w '%{http_code}' -H "X-Forwarded-Proto: $scheme" \
        -H 'X-Forwarded-For: 127.0.0.1' -H 'Host: game.test' http://127.0.0.1:8180/health)
    test "$code" = 403
done

# Test the actual vhost snippets without installing any proxy on the runner.
mkdir -p "$tmp/apache" "$tmp/edge"
# Choose an unprivileged ephemeral listener: hosted runners may already use 443.
# Only test copies change; deployed vhost templates still use standard HTTPS.
edge_port=$(python3 -c 'import socket; s=socket.socket(); s.bind(("127.0.0.1",0)); print(s.getsockname()[1])')
sed "s/<VirtualHost \*:443>/<VirtualHost *:$edge_port>/" deploy/rendered/apache.conf > "$tmp/apache/apache.conf"
sed "s/proxy_set_header Host game.test;/proxy_set_header Host game.test:$edge_port;/" deploy/rendered/nginx.conf > "$tmp/nginx.conf"
openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj /CN=game.test \
    -addext subjectAltName=DNS:game.test -keyout "$tmp/edge/privkey.pem" -out "$tmp/edge/fullchain.pem" 2>/dev/null
docker run -d --name mosco-ci-nginx --network host \
    -v "$tmp/nginx.conf:/etc/nginx/conf.d/default.conf:ro" \
    nginx:stable
curl --noproxy '*' --fail --retry 5 --retry-all-errors --retry-delay 1 -H 'X-Forwarded-For: 127.0.0.1' http://127.0.0.1:9080/health
test "$(curl --noproxy '*' --interface 127.0.0.2 -s -o /dev/null -w '%{http_code}' \
    -H 'X-Forwarded-For: 127.0.0.1' http://127.0.0.1:9080/health)" = 403
docker run -d --name mosco-ci-apache --network host -e "EDGE_PORT=$edge_port" \
    -v "$tmp/edge:/etc/letsencrypt/live/game.test:ro" -v "$tmp/apache:/etc/moscogame:ro" \
    httpd:2.4 sh -ec '
      sed -Ei "s/^#(LoadModule (ssl|socache_shmcb|headers|proxy|proxy_http)_module .*)/\\1/; s/^Listen 80$/Listen $EDGE_PORT/" conf/httpd.conf
      echo "Include /etc/moscogame/apache.conf" >> conf/httpd.conf
      echo "LogLevel warn ssl:info" >> conf/httpd.conf
      mkdir -p /var/log/apache2
      httpd -t
      exec httpd-foreground'
play() {
    curl --noproxy '*' --resolve "game.test:$edge_port:127.0.0.1" --cacert "$tmp/edge/fullchain.pem" \
        --fail --retry 8 --retry-all-errors --retry-delay 1 "https://game.test:$edge_port/health"
    local tv=(curl --noproxy '*' --resolve "game.test:$edge_port:127.0.0.1" --cacert "$tmp/edge/fullchain.pem" --fail -sS)
    "${tv[@]}" "https://game.test:$edge_port/tv.apk" -D "$tmp/headers" -o "$tmp/tv.apk"
    grep -i '^content-type: application/vnd.android.package-archive' "$tmp/headers"
    grep -i '^cache-control: no-store' "$tmp/headers"
    "${tv[@]}" "https://game.test:$edge_port/tv.txt" -o "$tmp/tv.txt"
    grep -Fx "$(cat tv/release/version.txt) $(sha256sum "$tmp/tv.apk" | cut -d' ' -f1)" "$tmp/tv.txt"
    "$ANDROID_HOME/build-tools/34.0.0/apksigner" verify --print-certs "$tmp/tv.apk" > "$tmp/signed"
    grep -F "certificate SHA-256 digest: $(cat "$tmp/cert1")" "$tmp/signed"
    MOSCO_MANAGER_INVITE=$(bash deploy/invite.sh) MOSCO_PROXY_TEST=1 MOSCO_PROXY_PORT="$edge_port" node tests/browser/smoke.cjs
}
echo 'Public HTTPS on Apache, HTTP on the private network'
play
# An intentionally non-secret marker must never be logged as a query or header.
curl --noproxy '*' --resolve "game.test:$edge_port:127.0.0.1" --cacert "$tmp/edge/fullchain.pem"     --fail "https://game.test:$edge_port/health?mosco-ci-secret-marker=1" >/dev/null
docker exec mosco-ci-apache sh -ec 'grep -F "/health" /var/log/apache2/moscogame-access.log; ! grep -F mosco-ci-secret-marker /var/log/apache2/moscogame-access.log'
docker exec mosco-ci-nginx sh -ec 'grep -F "/health" /var/log/nginx/moscogame-access.log; ! grep -F mosco-ci-secret-marker /var/log/nginx/moscogame-access.log' 

# Move TLS to Nginx without changing the app or database.
docker rm -f mosco-ci-apache mosco-ci-nginx
sha256sum deploy/.env > "$tmp/credentials"
python3 deploy/prepare.py --host game.test --direct --internet
sha256sum -c "$tmp/credentials"
sed -e "s/listen 443 ssl;/listen $edge_port ssl;/" -e "s/proxy_set_header Host game.test;/proxy_set_header Host game.test:$edge_port;/" \
    deploy/rendered/nginx-direct.conf > "$tmp/nginx-direct.conf"
docker run -d --name mosco-ci-nginx --network host \
    -v "$tmp/nginx-direct.conf:/etc/nginx/conf.d/default.conf:ro" \
    -v "$tmp/edge:/etc/letsencrypt/live/game.test:ro" nginx:stable
echo 'Public HTTPS on Nginx, Apache removed'
play
