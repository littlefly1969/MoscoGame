#!/usr/bin/env bash
# Experimental native worker; separate profile and container. Never run both engines on the same Echo.
set -euo pipefail
cd "$(dirname "$0")"
action=${1:-}
alias_name=${2:-}
[[ $alias_name =~ ^[a-z][a-z0-9-]{0,30}$ ]] || { echo 'Uso: bash deploy/echo-native.sh pair|start|status|stop|forget salotto' >&2; exit 2; }
host=$(sed -n 's/^GAME_HOST=//p' .env)
image=$(sed -n 's/^MOSCO_IMAGE=//p' .env)
[[ $host =~ ^[a-zA-Z0-9.-]+$ && $image =~ ^ghcr.io/littlefly1969/moscogame(@sha256:[0-9a-f]{64}|:sha-[0-9a-f]{40})$ ]] || exit 2
name="moscogame-echo-native-$alias_name"
data="$name-profile"
key="$name-key"
options=(--read-only --tmpfs /tmp:rw,noexec,nosuid,nodev,size=16m,mode=1777
    --cap-drop ALL --security-opt no-new-privileges:true --pids-limit 96
    --mount "type=volume,source=$data,target=/var/lib/echo-profile"
    --mount "type=volume,source=$key,target=/var/lib/echo-key"
    --workdir /echo-native --entrypoint dotnet --label "it.littlefly.mosco.echo-native=$alias_name")
remove_container() {
    if docker container inspect "$name" >/dev/null 2>&1; then
        [[ $(docker inspect --format '{{index .Config.Labels "it.littlefly.mosco.echo-native"}}' "$name") == "$alias_name" ]] || exit 3
        docker stop "$name" >/dev/null
        docker rm "$name" >/dev/null
    fi
}
case "$action" in
    pair|start)
        if docker container inspect "moscogame-echo-$alias_name" >/dev/null 2>&1; then
            echo 'Ferma il precedente servizio Node e verifica che nessun altro servizio usi questo Echo.' >&2; exit 3
        fi
        if [[ $action == pair ]]; then
            docker run --rm -it --name "$name-login" "${options[@]}" "$image" MoscoGame.Alexa.dll pair "https://$host"
        else
            docker run --rm "${options[@]}" "$image" MoscoGame.Alexa.dll has-profile
            remove_container
            docker run -d --restart unless-stopped --name "$name" "${options[@]}" "$image" MoscoGame.Alexa.dll serve "https://$host"
        fi
        ;;
    status) docker inspect --format '{{.State.Status}}' "$name"; docker logs --tail 15 "$name" ;;
    stop) remove_container ;;
    forget)
        echo 'Eliminare profilo .NET e chiave? Digita ELIMINA'
        read -r answer
        [[ $answer == ELIMINA ]] || exit 1
        remove_container
        docker volume rm "$data" "$key"
        ;;
    *) exit 2 ;;
esac
