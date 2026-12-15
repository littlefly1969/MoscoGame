#!/usr/bin/env bash
# One dedicated container per manually linked Echo. The login port is loopback-only.
set -euo pipefail
cd "$(dirname "$0")"
action=${1:-}
alias_name=${2:-}
[[ $alias_name =~ ^[a-z][a-z0-9-]{0,30}$ ]] || {
    echo 'Uso: bash deploy/echo.sh pair|start|status|stop|forget salotto' >&2
    exit 2
}
host=$(sed -n 's/^GAME_HOST=//p' .env)
image=$(sed -n 's/^MOSCO_IMAGE=//p' .env)
[[ $host =~ ^[a-zA-Z0-9.-]+$ && $image =~ ^ghcr.io/littlefly1969/moscogame(@sha256:[0-9a-f]{64}|:sha-[0-9a-f]{40})$ ]] || exit 2
name="moscogame-echo-$alias_name"
data="$name-profile"
key="$name-key"
options=(--read-only --tmpfs /tmp:rw,noexec,nosuid,nodev,size=16m,mode=1777
    --cap-drop ALL --security-opt no-new-privileges:true --pids-limit 96
    --mount "type=volume,source=$data,target=/var/lib/echo-profile"
    --mount "type=volume,source=$key,target=/var/lib/echo-key"
    --workdir /echo --entrypoint node --label "it.littlefly.mosco.echo=$alias_name")
remove_container() {
    if docker container inspect "$name" >/dev/null 2>&1; then
        [[ $(docker inspect --format '{{index .Config.Labels "it.littlefly.mosco.echo"}}' "$name") == "$alias_name" ]] || exit 3
        docker stop "$name" >/dev/null
        docker rm "$name" >/dev/null
    fi
}
case "$action" in
    pair)
        echo "Regia https://$host · Associazione $alias_name. Usa solo il tunnel SSH locale."
        docker run --rm -it --name "$name-login" --network host "${options[@]}" "$image" server.mjs pair "https://$host"
        ;;
    start)
        docker run --rm "${options[@]}" "$image" -e 'if(!require("fs").existsSync("/var/lib/echo-profile/profile.bin")) {console.error("Associa prima il dispositivo.");process.exit(1)}'
        remove_container
        docker run -d --restart unless-stopped --name "$name" "${options[@]}" "$image" server.mjs serve "https://$host"
        ;;
    status)
        docker inspect --format '{{.State.Status}}' "$name"
        docker logs --tail 8 "$name"
        ;;
    stop) remove_container ;;
    forget)
        echo "Eliminare profilo e chiave di $alias_name? Digita ELIMINA"
        read -r answer
        [[ $answer == ELIMINA ]] || exit 1
        remove_container
        docker volume rm "$data" "$key"
        ;;
    *) echo 'Comando Echo non valido.' >&2; exit 2 ;;
esac
