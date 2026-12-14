#!/usr/bin/env bash
# Privileged bootstrap. Never supply the code in a command-line argument.
set -euo pipefail
cd "$(dirname "$0")"
code=$(openssl rand -hex 16 | tr '[:lower:]' '[:upper:]')
hash=$(printf '%s' "$code" | sha256sum | cut -d' ' -f1 | tr '[:lower:]' '[:upper:]')
[[ $hash =~ ^[0-9A-F]{64}$ ]]
MOSCO_IMAGE=unused docker compose exec -T database psql -q -v ON_ERROR_STOP=1 -U postgres -d mosco <<SQL
BEGIN;
LOCK TABLE registration_invites IN SHARE ROW EXCLUSIVE MODE;
DELETE FROM registration_invites WHERE manager;
INSERT INTO registration_invites(digest,manager,expires) VALUES('$hash',true,now()+interval '30 minutes');
COMMIT;
SQL
printf '%s\n' "$code"
