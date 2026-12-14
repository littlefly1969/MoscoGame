#!/usr/bin/env bash
# Run only on an isolated CI runner. All certificates and proxy addresses are test fixtures.
set -euo pipefail
cd "$(dirname "$0")/.."
tmp=$(mktemp -d)
cleanup() {
    if [[ $? != 0 ]]; then
        docker logs mosco-ci-apache 2>&1 | tail -45 || true
        docker logs mosco-ci-nginx 2>&1 | tail -15 || true
    fi
    docker rm -f mosco-ci-apache mosco-ci-nginx >/dev/null 2>&1 || true
    MOSCO_IMAGE="$image" docker compose -f deploy/compose.yaml down || true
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
config=(python3 deploy/prepare.py --host game.test --apache 127.0.0.1 --internet)
"${config[@]}"
sha256sum deploy/.env deploy/certs/ca.pem > "$tmp/check"
"${config[@]}" --renew
sha256sum -c "$tmp/check"
bash deploy/run.sh "$archive"

# Test the actual vhost snippets without installing any proxy on the runner.
mkdir -p "$tmp/nginx" "$tmp/apache" "$tmp/edge"
cp deploy/certs/{ingress.key,ingress.pem,ca.pem} "$tmp/nginx/"
cp deploy/certs/ca.pem "$tmp/apache/"
cp deploy/rendered/apache.conf "$tmp/apache/"
openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj /CN=game.test \
    -addext subjectAltName=DNS:game.test -keyout "$tmp/edge/privkey.pem" -out "$tmp/edge/fullchain.pem" 2>/dev/null
docker run -d --name mosco-ci-nginx --network host \
    -v "$PWD/deploy/rendered/nginx.conf:/etc/nginx/conf.d/default.conf:ro" \
    -v "$tmp/nginx:/etc/moscogame:ro" nginx:stable
curl --noproxy '*' --resolve moscogame-ingress.internal:9443:127.0.0.1 --cacert deploy/certs/ca.pem --fail --retry 5 --retry-all-errors --retry-delay 1 https://moscogame-ingress.internal:9443/health
docker run -d --name mosco-ci-apache --network host --add-host moscogame-ingress.internal:127.0.0.1 \
    -v "$tmp/edge:/etc/letsencrypt/live/game.test:ro" -v "$tmp/apache:/etc/moscogame:ro" \
    httpd:2.4 sh -ec '
      sed -Ei "s/^#(LoadModule (ssl|socache_shmcb|headers|proxy|proxy_http)_module .*)/\\1/; s/^Listen 80$/Listen 443/" conf/httpd.conf
      echo "Include /etc/moscogame/apache.conf" >> conf/httpd.conf
      echo "LogLevel warn ssl:info" >> conf/httpd.conf
      httpd -t
      exec httpd-foreground'
curl --noproxy '*' --resolve game.test:443:127.0.0.1 --cacert "$tmp/edge/fullchain.pem" \
    --fail --retry 8 --retry-all-errors --retry-delay 1 https://game.test/health
MOSCO_MANAGER_INVITE=$(bash deploy/invite.sh) MOSCO_PROXY_TEST=1 node tests/browser/smoke.cjs
