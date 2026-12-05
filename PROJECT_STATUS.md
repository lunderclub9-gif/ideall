# IDEAL — Project Status

**Last updated:** 2026-12-05
**Current phase:** Phase 6 (backup & migration) — in progress
**Specification:** `docs/IDEAL_Master_Project_Specification_v2_EN.md` (v2.0)
**Audit:** artifact “IDEAL — Technical Audit & Architecture Recommendations” (companion to the spec)

## Owner decisions applied

| Decision | Answer used | Consequence |
|---|---|---|
| D-01 remote access | capability matrix: LAN + IPv6/port-forward wizard, no free relay | no relay work planned; firewall rule limited to the Private profile |
| D-02 single writer | accepted | desktop has no database reference at all; all writes go through IPC |
| D-04 passphrase + recovery code | mandatory at first run, DPAPI wrap for unattended start | implemented this session |
| D-10 stack | .NET 10 LTS + WPF, Kotlin/Compose for Android | unchanged |

## Overall

| Area | Status |
|---|---|
| Specification v2 | Complete |
| Phase 0 spike | Complete — gate conditional GO (`docs/PHASE0_RESULTS.md`) |
| Phase 1 — first-run security + installer sources | **Implemented, verified on Linux** |
| Phase 1 — MSI on Windows, SCM, DPAPI, WPF at runtime | **Not verified** (Linux host) |
| Phase 1 — `.resx` French extraction, CI pipeline | Not started |
| Feature work (Phase 2+) | Not started |

## What works, verified on Linux

- .NET 10 solution, 10 projects + tests; WPF/WinForms compile-verified.
- SQLCipher encryption at rest; forward-only migrations; server-assigned sequence; per-record revisions.
- mTLS sync: handshake, push, pull, idempotent replay, conflict refusal, anonymous 401.
- Encrypted, Ed25519-signed backups; verify; retention; restore into a different directory with only the owner passphrase.
- **First-run setup** (new): unprovisioned install runs a setup-only IPC surface; passphrase policy; recovery code shown once and typed back; vault written only on confirmation; service switches to normal mode **in the same process**.
- **Key hierarchy** (new): versioned `keyvault.bin` with passphrase, recovery and machine (DPAPI) slots; atomic write; Phase 0 `dek.bin` adopted then deleted; Phase 0 vault format still readable.
- **Least privilege**: no plaintext data key on disk after setup; data key only obtained by unwrapping the vault.
- **Installer sources** (new): WiX v5 MSI with service registration (virtual account, delayed auto-start, SCM recovery), data-directory ACLs, Private-profile firewall rule, Start-menu shortcut, uninstall that keeps data.
- **Phase 1 end-to-end**: `scripts/phase1-verify.sh` → `PHASE1_VERIFY_PASS`.
- 38/38 automated tests.

## What is NOT verified

MSI build/install (WiX refuses to run off Windows) · SCM registration, resume after reboot/logoff · real DPAPI unwrap at service start · data-directory ACLs and service-SID resolution · firewall rule · tray autostart and toasts · WPF setup window and main shell at runtime · Windows RSS.

## Known limitations (must be closed before shipping)

- **Standard-user IPC token**: the token inherits an ACL that excludes `Users`, so only the installing administrator's desktop can connect today. Fix: owner-SID-scoped token captured over the setup pipe.
- Probe device certificate instead of the pairing flow (pairing UI is Phase 1 remainder).
- No blob transfer, no conflict UI, no field-level merge.
- French strings are literals; no `.resx` and no CI gate yet.
- Installer is unsigned; no UI sequence; flat `app\` directory until the Phase 7 updater.

## Next actions

1. Build/install the MSI on a clean Windows 11 machine; run the checklist in `installer/README.md`.
2. Scope the IPC token to the owner SID (standard-user support).
3. Pairing code + SAS flow over IPC, replacing the probe certificate.
4. `.resx` extraction with the “no string literals” CI gate; CI runs `phase1-verify.sh`.
