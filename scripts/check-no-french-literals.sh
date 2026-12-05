#!/usr/bin/env bash
# Fails if any French-accented character appears in src/**/*.cs (excluding generated files).
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
if grep -rn '[éèêëàâäôöùûüçîïÉÈÊËÀÂÄÔÖÙÛÜÇÎÏ]' src --include='*.cs' \
   | grep -v '/obj/' | grep -v '/bin/' | grep -v '.Designer.cs'; then
    echo "ERROR: French literals found in src/" >&2
    exit 1
fi
echo "OK: no French literals in src/"