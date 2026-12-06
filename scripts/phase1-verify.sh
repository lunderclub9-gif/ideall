#!/usr/bin/env bash
# IDEAL — Phase 1 verification (Linux/CI).
#
# Proves, on this host:
#   1. an unprovisioned install starts in SETUP mode and refuses data access;
#   2. first-run setup goes through the real IPC surface (begin → recovery code → confirm);
#   3. the service switches to normal mode in the same process and unlocks the key with the
#      machine protector (DPAPI is replaced by IDEAL_MACHINE_KEY_FILE off Windows);
#   4. no plaintext data key exists on disk;
#   5. the Phase 0 behaviours still hold: mTLS sync round-trip, backup, restore elsewhere.
#
# It does NOT prove Windows-specific behaviour: MSI install, SCM registration, reboot,
# firewall, DPAPI, WPF. Those stay untested until run on a real Windows 11 machine.

set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="$ROOT/artifacts/phase1"
PORT="${IDEAL_PORT:-8444}"

export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export PATH="$DOTNET_ROOT:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
export IDEAL_DATA_DIR="$OUT/data"
export IDEAL_PORT="$PORT"
export IDEAL_MACHINE_KEY_FILE="$OUT/machine.key"
# Phase 1 still uses the provisional probe device certificate (pairing is not built yet).
export IDEAL_SYNC_PROBE=1

rm -rf "$OUT"
mkdir -p "$OUT"

SERVER_DLL="$ROOT/src/Ideal.Server/bin/Release/net10.0/Ideal.Server.dll"
CLIENT_DLL="$ROOT/src/Ideal.Client/bin/Release/net10.0/Ideal.Client.dll"

step() { echo; echo "===== $* ====="; }
FAILED=0

step "1/9 État initial : installation non configurée"
dotnet "$SERVER_DLL" --setup-status | tee "$OUT/setup-status.json" || exit 1
grep -q '"state":"unprovisioned"' "$OUT/setup-status.json" || { echo "FAIL: état initial inattendu"; exit 1; }

step "2/9 Démarrage du service en mode configuration"
dotnet "$SERVER_DLL" > "$OUT/server.log" 2>&1 &
SERVER_PID=$!
# Never leave a listener behind if a step fails: the next run would hit "address already in use".
trap 'kill "$SERVER_PID" 2>/dev/null; wait "$SERVER_PID" 2>/dev/null' EXIT
for _ in $(seq 1 60); do
  grep -q "IDEAL_SERVER_SETUP_REQUIRED" "$OUT/server.log" 2>/dev/null && break
  sleep 0.5
done
if ! grep -q "IDEAL_SERVER_SETUP_REQUIRED" "$OUT/server.log"; then
  echo "FAIL: le mode configuration n'a pas démarré"; tail -30 "$OUT/server.log"; kill "$SERVER_PID" 2>/dev/null; exit 1
fi
grep "IDEAL_SERVER_SETUP_REQUIRED" "$OUT/server.log" | sed 's/^/  /'

step "3/9 Les méthodes de données sont refusées avant configuration"
if dotnet "$CLIENT_DLL" list > "$OUT/pre-setup-list.txt" 2>&1; then
  echo "FAIL: document.list a répondu avant la configuration"; FAILED=1
else
  echo "OK   document.list refusé"; sed 's/^/  /' "$OUT/pre-setup-list.txt"
fi

step "4/9 Première configuration via IPC (phrase de passe → code → confirmation)"
printf '%s' 'cheval-orage-42-tulipe' > "$OUT/passphrase.txt"
chmod 600 "$OUT/passphrase.txt"

dotnet "$CLIENT_DLL" setup-begin "$OUT/passphrase.txt" "$OUT/recovery-code.txt" | tee "$OUT/setup-begin.json" || exit 1
SETUP_ID=$(grep -o '"setupId":"[^"]*"' "$OUT/setup-begin.json" | cut -d'"' -f4)
[ -n "$SETUP_ID" ] || { echo "FAIL: setupId absent"; exit 1; }
echo "  setupId=$SETUP_ID"

dotnet "$CLIENT_DLL" setup-confirm "$SETUP_ID" "$OUT/recovery-code.txt" | tee "$OUT/setup-confirm.json" || exit 1
grep -q '"ok":true' "$OUT/setup-confirm.json" || { echo "FAIL: confirmation refusée"; exit 1; }

step "5/9 Passage en mode normal dans le même processus"
for _ in $(seq 1 120); do
  grep -q "IDEAL_SERVER_READY" "$OUT/server.log" 2>/dev/null && break
  sleep 0.5
done
if ! grep -q "IDEAL_SERVER_READY" "$OUT/server.log"; then
  echo "FAIL: le serveur n'a pas démarré après configuration"; tail -40 "$OUT/server.log"; kill "$SERVER_PID" 2>/dev/null; exit 1
fi
grep "IDEAL_SERVER_READY" "$OUT/server.log" | sed 's/^/  /'
FINGERPRINT=$(grep -o '"fingerprint":"[A-F0-9]*"' "$OUT/server.log" | tail -1 | cut -d'"' -f4)

step "6/9 Aucune clé de données en clair sur le disque"
if [ -e "$IDEAL_DATA_DIR/keys/dek.bin" ]; then
  echo "FAIL: dek.bin (clé en clair) existe encore"; FAILED=1
else
  echo "OK   dek.bin absent"
fi
[ -f "$IDEAL_DATA_DIR/keys/keyvault.bin" ] && echo "OK   keyvault.bin présent" || { echo "FAIL: keyvault absent"; FAILED=1; }
ls -l "$IDEAL_DATA_DIR/keys" | sed 's/^/  /'

step "7/9 Aller-retour TLS (mTLS + push + rejeu + pull + conflit + 401)"
DEVICE_PFX="$IDEAL_DATA_DIR/keys/probe-device.pfx"
if [ ! -f "$DEVICE_PFX" ]; then
  echo "FAIL: certificat de sonde absent (le mode normal doit le générer)"; FAILED=1
fi
dotnet "$CLIENT_DLL" sync-probe "$DEVICE_PFX" "$FINGERPRINT" "https://127.0.0.1:$PORT" | tee "$OUT/sync-probe.txt"
PROBE_STATUS=${PIPESTATUS[0]}
[ "$PROBE_STATUS" -eq 0 ] || FAILED=1

step "8/9 Sauvegarde chiffrée via IPC"
dotnet "$CLIENT_DLL" backup | tee "$OUT/backup.json" || FAILED=1
grep -q '"verified":true' "$OUT/backup.json" || { echo "FAIL: sauvegarde non vérifiée"; FAILED=1; }

step "9/9 Restauration sur un autre dossier, avec la phrase de passe seule"
kill "$SERVER_PID" 2>/dev/null
wait "$SERVER_PID" 2>/dev/null
trap - EXIT

BACKUP_FILE=$(grep -o '"file":"[^"]*"' "$OUT/backup.json" | cut -d'"' -f4)
REPLACEMENT="$OUT/replacement-pc"
mkdir -p "$REPLACEMENT"
dotnet "$CLIENT_DLL" restore \
  "--backup=$BACKUP_FILE" \
  "--data=$REPLACEMENT" \
  "--vault=$IDEAL_DATA_DIR/keys/keyvault.bin" \
  "--pub=$IDEAL_DATA_DIR/keys/update-signing.pub" \
  "--passphrase=cheval-orage-42-tulipe" | tee "$OUT/restore.json" || FAILED=1
grep -q '"ok":true' "$OUT/restore.json" || { echo "FAIL: restauration échouée"; FAILED=1; }

echo
if [ "$FAILED" -eq 0 ]; then echo "PHASE1_VERIFY_PASS"; else echo "PHASE1_VERIFY_FAIL"; fi
exit "$FAILED"
