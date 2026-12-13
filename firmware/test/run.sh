#!/usr/bin/env sh
set -eu

test_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
mosco_test_bin=$(mktemp "${TMPDIR:-/tmp}/mosco-test.XXXXXX" 2>/dev/null ||
    mktemp "$test_dir/mosco-test.XXXXXX")
trap 'rm -f -- "$mosco_test_bin"' EXIT

"${CC:-cc}" -std=c17 -Wall -Wextra -Werror -pedantic -I "$test_dir/../main" \
    "$test_dir/../main/logic.c" "$test_dir/logic_test.c" -o "$mosco_test_bin"
"$mosco_test_bin"
