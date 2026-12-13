#!/usr/bin/env bash
# Local debug resources only. Extract the public certificate, never the private key.
set -euo pipefail
cd "$(dirname "$0")/.."
dest=tv/app/src/debug/res
if [[ $# != 1 ]]; then echo "Uso: bash scripts/prepare-tv-ca.sh percorso-ca.pem" >&2; exit 2; fi
openssl x509 -in "$1" -noout -checkend 0
openssl x509 -in "$1" -noout -ext basicConstraints | grep -q 'CA:TRUE'
mkdir -p "$dest/raw" "$dest/xml"
openssl x509 -in "$1" -out "$dest/raw/mosco_ca.pem"
cat > "$dest/xml/network_security_config.xml" <<'XML'
<?xml version="1.0" encoding="utf-8"?>
<network-security-config>
    <base-config cleartextTrafficPermitted="false">
        <trust-anchors>
            <certificates src="@raw/mosco_ca" />
        </trust-anchors>
    </base-config>
</network-security-config>
XML
echo 'APK debug configurato per la sola CA locale.'
