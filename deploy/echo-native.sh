#!/usr/bin/env bash
# Experimental native worker; separate profile and container. Never run both engines on the same Echo.
set -euo pipefail
cd "$(dirname "$0")"
action=${1:-}
alias_name=${2:-}
[[ $alias_name =~ ^[a-z][a-z0-9-]{0,30}$ ]] || { echo 'Uso: bash deploy/echo-native.sh pair|select|start|status|stop|forget salotto' >&2; exit 2; }
host=$(sed -n 's/^GAME_HOST=//p' .env)
image=$(sed -n 's/^MOSCO_IMAGE=//p' .env)
if [[ -n ${MOSCO_ECHO_IMAGE:-} ]]; then
    [[ $MOSCO_ECHO_IMAGE =~ ^ghcr.io/littlefly1969/moscogame@sha256:[0-9a-f]{64}$ ]] || exit 2
    image=$MOSCO_ECHO_IMAGE
fi
[[ $host =~ ^[a-zA-Z0-9.-]+$ && $image =~ ^ghcr.io/littlefly1969/moscogame(@sha256:[0-9a-f]{64}|:sha-[0-9a-f]{40})$ ]] || exit 2
name="moscogame-echo-native-$alias_name"
data="$name-profile"
key="$name-key"
key_mount="type=volume,source=$key,target=/var/lib/echo-key"
if [[ -n ${MOSCO_ECHO_KEY_DIR:-} ]]; then
    [[ $MOSCO_ECHO_KEY_DIR == /* && -d "$MOSCO_ECHO_KEY_DIR/$alias_name" ]] || { echo "Prepara la directory chiave dedicata su supporto separato." >&2; exit 2; }
    key_mount="type=bind,source=$MOSCO_ECHO_KEY_DIR/$alias_name,target=/var/lib/echo-key"
fi
options=(--read-only --tmpfs /tmp:rw,noexec,nosuid,nodev,size=16m,mode=1777
    --cap-drop ALL --security-opt no-new-privileges:true --pids-limit 96
    --mount "type=volume,source=$data,target=/var/lib/echo-profile"
    --mount "$key_mount"
    --workdir /echo-native --entrypoint dotnet --label "it.littlefly.mosco.echo-native=$alias_name")
remove_container() {
    if docker container inspect "$name" >/dev/null 2>&1; then
        [[ $(docker inspect --format '{{index .Config.Labels "it.littlefly.mosco.echo-native"}}' "$name") == "$alias_name" ]] || exit 3
        docker stop "$name" >/dev/null
        docker rm "$name" >/dev/null
    fi
}
case "$action" in
    pair|select|start)
        if docker container inspect "moscogame-echo-$alias_name" >/dev/null 2>&1; then
            echo 'Ferma il precedente servizio Node e verifica che nessun altro servizio usi questo Echo.' >&2; exit 3
        fi
        if [[ $action == pair ]]; then
            docker run --rm -it --name "$name-login" "${options[@]}" "$image" MoscoGame.Alexa.dll pair "https://$host"
        else
            docker run --rm "${options[@]}" "$image" MoscoGame.Alexa.dll has-profile
            if [[ $action == select && ( ! -t 0 || ! -t 1 ) ]]; then
                echo "Seleziona l'uscita da un terminale interattivo." >&2; exit 2
            fi
            remove_container
            selection=0
            if [[ $action == select ]]; then
                docker run --rm -it --name "$name-login" "${options[@]}" "$image" MoscoGame.Alexa.dll select "https://$host" || selection=$?
                if ((selection)); then echo "Selezione non riuscita. Riavvio con il profilo salvato." >&2; fi
            fi
            docker run -d --restart unless-stopped --name "$name" "${options[@]}" "$image" MoscoGame.Alexa.dll serve "https://$host"
            exit "$selection"
        fi
        ;;
    status) docker inspect --format '{{.State.Status}}' "$name"; docker logs --tail 15 "$name" ;;
    stop) remove_container ;;
    forget)
        echo 'Ferma il servizio e rimuovi la registrazione del dispositivo/app dal tuo account Amazon. La cancellazione locale non revoca il refresh token. Digita HO REVOCATO dopo averlo fatto.'
        read -r answer
        [[ $answer == "HO REVOCATO" ]] || exit 1
        remove_container
        docker run --rm "${options[@]}" "$image" MoscoGame.Alexa.dll forget-local
        docker volume rm "$data"
        if [[ -z ${MOSCO_ECHO_KEY_DIR:-} ]]; then docker volume rm "$key"; fi
        ;;
    *) exit 2 ;;
esac
