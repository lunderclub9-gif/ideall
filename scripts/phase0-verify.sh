#!/usr/bin/env bash
# IDEAL — Phase 0 verification is superseded.
#
# Phase 1 replaced the plaintext-dek provisioning with first-run setup and moved the data
# key into keyvault.bin, so the old script's `--provision --passphrase=...` step no longer
# exists. scripts/phase1-verify.sh covers every Phase 0 check (IPC, mTLS round-trip,
# backup, cross-directory restore) plus setup mode, the IPC provisioning flow and the
# absence of a plaintext key. This wrapper keeps the old path working.
exec "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/phase1-verify.sh" "$@"
