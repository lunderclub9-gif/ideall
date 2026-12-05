# IDEAL — Roadmap

Derived from the audit; Phase 0 is complete. Effort figures are developer-weeks for one experienced developer.

| Phase | Content | Weeks | Gate |
|---|---|---|---|
| **0 — Risk spike** ✅ | Service process, IPC, SQLCipher, mTLS sync round-trip, backup/restore, memory | 2 | **Conditional GO** (see `docs/PHASE0_RESULTS.md`) |
| **1 — Foundation** | ✅ MSI sources + service registration, ✅ first-run passphrase + recovery code, ✅ DPAPI wrap, ⬜ pairing with SAS, ⬜ `.resx` + French gate, ⬜ CI with end-to-end restore, ⬜ Windows verification of Phase 0/1 | 3 | Install on clean Win 11 → owner set up → service auto-starts → one device paired; uninstall/reinstall keeps data |
| **2 — Document core** | Folders (depth ≤ 32), categories, document types, custom fields, attachments with content-addressed blobs, versions, trash, FTS5 with accent folding, dashboard skeleton | 5 | 5,000-document fixture; search < 200 ms; blob GC correct; flat memory while browsing |
| **3 — Business modules** | Contracts, invoices (tracking), vehicles, clients, suppliers, archive, CSV/print export | 4 | Contract with PDF + expiry reminders; invoice due dates; vehicle insurance/inspection |
| **4 — Reminders & calendar** | Rules + materialised occurrences, snooze, completion, history, month/week/day views, tray toasts, Android alarms with reboot rescheduling | 4 | Fires with the PC off (phone) and phone offline (PC); no duplicates after reboot; DST safe |
| **5 — Android + sync hardening** | Compose app, outbox, resumable blob transfer, conflict inbox, device management | 5 | 3 clients converge; interrupted upload resumes; conflict resolved without loss; revoked device refused |
| **6 — Backup & migration** | Snapshot + incremental blobs, external drive, 30-day retention, restore-verify, replacement PC | 3 | Full restore on a clean VM with matching counts and hashes; devices resume without re-pairing |
| **7 — Updates** | Release manifest, Ed25519, two-stage updater, rollback, Android `PackageInstaller` flow | 2 | N → N+1 with data intact; tampered artifact rejected; failed migration rolls back |
| **8 — Hardening & release** | Performance gates on 4 GB VM, accessibility, French proofreading, security review, docs | 3 | All Phase 0/Windows/Android criteria demonstrated |

**Total:** ≈ 31 developer-weeks (~7 months). A cut-down MVP (0–2, 4–6) lands near 18–20 weeks (~4.5 months).

## Rules

- No phase starts before the previous exit criteria are demonstrated on a real Windows 11 machine and a real Android device.
- Never delete or recreate a database; never reset user data during an update.
- Every release runs the end-to-end restore.

## Decisions

D-01, D-02, D-04 and D-10 are answered with the recommended options and are reflected in the code. Remaining decisions (D-03, D-05 … D-09, D-11 … D-13) block their own phases only.

## Phase 1 progress

Done: versioned keyvault (passphrase / recovery / DPAPI slots), setup-mode IPC, recovery-code confirmation, Phase 0 key adoption, WiX MSI sources (service, ACLs, firewall, shortcut), desktop setup window, pairing flow over IPC (begin/claim/cancel, SAS, device cert, registration), 10+4 new tests, `scripts/phase1-verify.sh`.

Remaining: owner-SID-scoped IPC token (standard users), `.resx`, CI pipeline, and all Windows-side verification.


## Audit 2026-12-05 — priorités immédiates

Le stockage des blobs a été corrigé dans la branche `audit-and-foundation`. Les prochaines sorties de phase doivent maintenant ajouter les tests de migration et de corruption des blobs, compléter la navigation WPF et ses modules documentaires, finaliser le transfert de blobs et l’interface de conflits, puis valider pairing/Keystore/WorkManager/notifications sur Android réel. La validation MSI, SCM, ACL Named Pipe, SID, DPAPI et l’installation sur Windows 11 propre reste obligatoire avant toute release.
