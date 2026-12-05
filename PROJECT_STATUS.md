# IDEAL — Project Status

**Last updated:** 2026-12-05
**Current phase:** Phase 0 (risk spike) — executed, gate **conditional GO**
**Specification:** `docs/IDEAL_Master_Project_Specification_v2_EN.md` (v2.0)
**Audit:** artifact “IDEAL — Technical Audit & Architecture Recommendations” (companion to the spec)

## Overall

| Area | Status |
|---|---|
| Specification v2 | Complete, awaiting owner decisions D-01 … D-13 |
| Phase 0 spike | Implemented and measured (see `docs/PHASE0_RESULTS.md`) |
| Phase 1 (foundation) | **Not started** — blocked on owner decisions D-01, D-02, D-04, D-10 |
| Feature work | **Not started** (out of Phase 0 scope by instruction) |

## What exists and works (verified on Linux)

- .NET 10 solution, 10 projects, clean build including WPF and WinForms (compile-verified).
- SQLCipher encryption at rest, forward-only migrations, server-assigned change sequence, per-record revisions.
- Named-pipe IPC with token authentication, used by CLI and referenced by desktop/tray.
- mTLS sync: handshake, push, pull, idempotent replay, conflict refusal, anonymous 401.
- Encrypted, Ed25519-signed backup container; verify; retention; restore into a different data directory using only the owner passphrase.
- 28/28 automated tests.

## What is NOT verified

Windows service registration and reboot/logoff survival · Windows firewall rule · tray autostart and toasts · DPAPI key wrap · WPF UI at runtime · Windows RSS · Android client.

## Known technical debt (deliberate, Phase 0 only)

Data key stored as a permissions-protected file (no passphrase/DPAPI wrap at service start) · probe device certificate instead of the pairing flow · no blob transfer · French strings as literals (no `.resx`, no CI gate) · no conflict-resolution UI · no field-level merge.

## Next recommended action

Owner answers **D-01, D-02, D-04, D-10** (and confirms D-06/D-07 if unchanged), then Phase 1 begins: MSI + service registration, first-run setup with passphrase and recovery code, DPAPI wrap, pairing flow with SAS, `.resx` extraction, CI pipeline with the end-to-end restore test.
