#!/usr/bin/env bash
# IDEAL — Phase 0 verification.
#
# Proves, on this host: service process lifecycle, named-pipe IPC, a real mTLS sync
# round-trip, encrypted backup, and restore into a *different* data directory using only
# the owner passphrase (the replacement-PC path).
#
# It does NOT prove Windows-specific behaviour (SCM service registration, firewall,
# toasts, DPAPI). Those are listed as untested in docs/PHASE0_RESULTS.md.

set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="$ROOT/artifacts/phase0"
PASSPHRASE="ideal-phase0-passphrase"
PORT="${IDEAL_PORT:-8443}"

export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export PATH="$DOTNET_ROOT:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
export IDEAL_DATA_DIR="$OUT/data"
export IDEAL_PORT="$PORT"

rm -rf "$OUT"
mkdir -p "$OUT"

SERVER_DLL="$ROOT/src/Ideal.Server/bin/Debug/net10.0/Ideal.Server.dll"
CLIENT_DLL="$ROOT/src/Ideal.Client/bin/Debug/net10.0/Ideal.Client.dll"

step() { echo; echo "===== $* ====="; }

step "1/7 Provisioning (keys, local CA, device certificate)"
dotnet "$SERVER_DLL" --provision "--passphrase=$PASSPHRASE" | tee "$OUT/provision.json" || exit 1

DEVICE_PFX="$IDEAL_DATA_DIR/keys/probe-device.pfx"
FINGERPRINT=$(grep -o '"serverFingerprint":"[A-F0-9]*"' "$OUT/provision.json" | cut -d'"' -f4)
echo "device certificate: $DEVICE_PFX"
echo "pinned fingerprint: $FINGERPRINT"

step "2/7 Starting the server process"
dotnet "$SERVER_DLL" > "$OUT/server.log" 2>&1 &
SERVER_PID=$!
echo "pid=$SERVER_PID"

for _ in $(seq 1 60); do
  grep -q IDEAL_SERVER_READY "$OUT/server.log" 2>/dev/null && break
  sleep 0.5
done

if ! grep -q IDEAL_SERVER_READY "$OUT/server.log"; then
  echo "SERVER FAILED TO START"; tail -30 "$OUT/server.log"; kill "$SERVER_PID" 2>/dev/null; exit 1
fi
grep IDEAL_SERVER_READY "$OUT/server.log" | sed 's/^/  /'

step "3/7 IPC status (proves the desktop channel)"
dotnet "$CLIENT_DLL" status | tee "$OUT/ipc-status.json" || echo "  (IPC status failed)"

step "4/7 TLS sync round-trip (mTLS + push + idempotent replay + pull + conflict + anonymous 401)"
dotnet "$CLIENT_DLL" sync-probe "$DEVICE_PFX" "$FINGERPRINT" "https://127.0.0.1:$PORT" | tee "$OUT/sync-probe.txt"
PROBE_STATUS=${PIPESTATUS[0]}

step "5/7 Encrypted backup through IPC"
dotnet "$CLIENT_DLL" backup | tee "$OUT/backup.json"
BACKUP_FILE=$(grep -o '"file":"[^"]*"' "$OUT/backup.json" | cut -d'"' -f4)

step "6/7 Restore into a fresh data directory using ONLY the passphrase"
RESTORE_DIR="$OUT/replacement-pc"
mkdir -p "$RESTORE_DIR/data"
dotnet "$CLIENT_DLL" restore \
  "--backup=$BACKUP_FILE" \
  "--data=$RESTORE_DIR" \
  "--vault=$IDEAL_DATA_DIR/keys/keyvault.bin" \
  "--pub=$IDEAL_DATA_DIR/keys/update-signing.pub" \
  "--passphrase=$PASSPHRASE" | tee "$OUT/restore.json"
RESTORE_STATUS=${PIPESTATUS[0]}

step "7/7 Memory (server process, this host)"
RSS_KB=$(awk '/VmRSS/ {print $2}' "/proc/$SERVER_PID/status" 2>/dev/null)
HWM_KB=$(awk '/VmHWM/ {print $2}' "/proc/$SERVER_PID/status" 2>/dev/null)
echo "VmRSS=${RSS_KB} kB  peak(VmHWM)=${HWM_KB} kB"
echo "{\"vmRssKb\":${RSS_KB:-0},\"vmHwmKb\":${HWM_KB:-0}}" > "$OUT/memory.json"

step "Stopping server"
kill "$SERVER_PID" 2>/dev/null
wait "$SERVER_PID" 2>/dev/null
echo "server stopped"

step "RESULT"
echo "sync probe exit:    $PROBE_STATUS"
echo "restore exit:       $RESTORE_STATUS"
echo "server RSS:         ${RSS_KB} kB"
echo "artifacts:          $OUT"
grep -c '^OK' "$OUT/sync-probe.txt" 2>/dev/null | sed 's/^/sync checks passed: /'
grep -c '^FAIL' "$OUT/sync-probe.txt" 2>/dev/null | sed 's/^/sync checks failed: /'
