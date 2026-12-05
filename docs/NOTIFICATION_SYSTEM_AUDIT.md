# IDEAL V1 — Repository and Implementation Audit

**Audit date:** 2026-12-06  
**Repository:** `lunderclub9-gif/ideall`  
**Audit branch reviewed:** `audit-and-foundation`  
**New work branch:** `notification-system-v1`  
**Baseline on main:** `1a04d44845b4892561b1c31516b42134279802f7`  
**Audit branch head:** `7faf5aad09f01d736d61108ad9909550a1eac3fb`

## 1. Git and repository findings

- Default branch is `main`.
- Branches present at audit time: `main`, `audit-and-foundation`.
- PR #1, “Audit and foundation”, is open from `audit-and-foundation` into `main`.
- Compare result: `audit-and-foundation` is 52 commits ahead and 0 behind `main`; main is not a newer descendant.
- `notification-system-v1` was created from `audit-and-foundation`. No merge into main was performed; no branch was deleted; no history was rewritten.
- The audit branch's latest GitHub Actions build failed. The current head is therefore not CI-verified.

## 2. Solution structure observed

The solution is .NET 10 / C# and contains these projects:

| Project | Observed responsibility | V1 assessment |
|---|---|---|
| Ideal.Contracts | DTOs, protocol, JSON framing, localized resource access | Reuse |
| Ideal.Data | SQLCipher database, migrations, document/business services, reminder rules/occurrences | Reuse; reminder domain incomplete |
| Ideal.Security | Password/key protection, cryptography, certificates, signatures | Reuse after security review |
| Ideal.Server | Windows service/host, named-pipe IPC, HTTPS sync endpoints, backup scheduling | Reuse; add reminder scheduling and delivery ledger |
| Ideal.IpcClient | Authenticated pipe client used by desktop/tray | Reuse |
| Ideal.Desktop | WPF interface | Existing UI is partial and contains legacy ERP navigation |
| Ideal.Tray | WinForms per-user tray process; health polling and service-down balloon tip | Rework into native toast host; current balloon is not reminder toast delivery |
| Ideal.Sync | mTLS endpoints, push/pull, sequencing and conflict records | Reuse and extend for V1 entities/blobs |
| Ideal.Backup | Encrypted, signed backup/restore, retention | Reuse; verify actual scheduling/external drive automation |
| Ideal.Client | CLI setup/diagnostics/probe harness | Reuse for diagnostics, not primary UX |

Android project is a small Kotlin/Jetpack Compose Gradle application with Room/SQLCipher data and a partial sync client. The visible MainActivity only renders “IDEAL Companion”; no complete reminder/task UI exists.

## 3. Feature implementation status

Status definitions: **Implemented** means code path exists and is integrated; **Partial** means a subset exists; **Placeholder** means scaffolding only; **Missing** means no implementation found; **Unverified** means hardware/platform behavior was not exercised.

| Feature | Status | Evidence / gap |
|---|---|---|
| SQLCipher database | Partial / code present | DatabaseFactory and migrations exist; SQLCipher package/configuration and Windows key protection require runtime verification |
| Versioned migrations | Implemented in code | Migrations.cs reports current version 13; migration tests exist; production upgrade matrix incomplete |
| Document CRUD | Partial | DocumentService and IPC list/create/update/delete exist; WPF offers basic document list/create/delete only |
| Folders/categories/types/fields/versions/search | Partial | Data services and schema exist; complete WPF workflows and coverage need confirmation |
| Encrypted BlobStore | Implemented in code; runtime caveats | AES-GCM chunk framing and attachment services exist; test large files, interruption and Windows file permissions |
| Entity attachments | Partial | EntityAttachmentService and IPC used by legacy entity windows; V1 reminder/task attachment relations absent |
| Reminder rule/occurrence tables | Partial | ReminderService can create/list rules, add/list occurrences, complete and snooze |
| Reminder editing/archive/deletion | Missing/partial | ReminderService has no full update/archive/delete API |
| Recurrence calculations | Missing | RRULE is stored as text; no recurrence parser/materializer found |
| Reminder scheduler | Missing | No due-reminder background scheduler or durable dispatch ledger found |
| Duplicate delivery prevention | Missing | No reminder occurrence delivery idempotency/acknowledgement ledger found |
| Overdue/upcoming/history queries | Partial | Due occurrence query exists; full lifecycle queries and history semantics absent |
| Windows native reminder toasts | Missing | Ideal.Tray only checks server health and shows a balloon when service stops |
| Toast deep-link/actions | Missing | No reminder activation/action integration found |
| WPF reminder screens | Missing | Current WPF shell focuses on documents and older business modules |
| Tasks | Missing | No task domain/table/service/IPC found |
| Calendar | Missing | No calendar UI/query service found |
| Android app shell | Placeholder | MainActivity displays static text |
| Android local reminder/task data | Missing | Room currently includes document/client/sync operation structures, not reminder/task lifecycle |
| Android sync client | Partial | Push/pull code exists but is document-shaped and not complete for all V1 entities |
| Device pairing | Partial | Pairing service/IPC and certificate issuance exist; end-to-end Android pairing UX is absent |
| Device revocation UI | Unverified/missing | Device records exist; full owner workflow and device-side enforcement not proven |
| Attachment sync | Missing/partial | Existing sync payload is document-focused; resumable encrypted blob transfer not found |
| Conflict detection | Partial | Server revision/baseRev conflict records exist; conflict resolution UI and convergence tests absent |
| Backup container | Partial/implemented code | IDB2 encrypted/signed incremental backup and legacy IDB1 read path exist |
| Backup daily scheduling | Partial | BackupScheduler performs startup catch-up and daily loop; external-drive automation is not shown as integrated |
| Backup restore | Partial | Verify/restore code and smoke tests exist; clean replacement-PC Windows restore not proven |
| Automatic Windows updates | Missing | Architecture says updater planned; no verified installer/update/signature/rollback flow |
| Android update notices | Missing | No version-check/update-notice flow found |
| French localization | Partial | resx resource extraction exists; UI audit and Android French strings incomplete |
| CI | Failing | Latest audit branch run failed at C# compile in IpcTests.cs; fixed on new branch by commit `f219092`, pending rerun |
| Windows WPF/service runtime | Unverified | Linux CI cannot prove SCM, ACL, DPAPI, toast activation or WPF behavior |
| Android build/device runtime | Unverified | Android README states SDK/build/device steps have not been executed |

## 4. Confirmed CI defect

Latest audit branch run: [GitHub Actions run 47582759411](https://github.com/lunderclub9-gif/ideall/actions/runs/47582759411).

The compiler reported syntax errors in `tests/Ideal.Tests/IpcTests.cs` around the fleet expense JSON initializer (line 144): the `expenseDateUtc` property was malformed. Corrected on `notification-system-v1` in commit `f2190920f3ea8338258c1655fed2a20b60ab569c`. This fix has not yet been re-run by CI at the time of this audit.

## 5. Security and data-preservation observations

- WPF currently uses Ideal.IpcClient; the architecture document says desktop does not reference Ideal.Data. Preserve this single-writer boundary.
- IPC uses a local named pipe and token; Windows ACL/SID enforcement must be verified on Windows, not inferred from Linux tests.
- Pairing uses a one-time code/SAS and local CA certificate issuance in server code; Android pairing UX and certificate persistence remain incomplete.
- Database migration history is forward-only; do not edit historical migrations or drop old business tables as part of V1 scope conversion.
- BlobStore has a legacy plaintext migration path. Keep backward compatibility and verify the encryption key is never omitted.
- Backup format uses signed AES-GCM envelope; recovery on another Windows PC must be tested with the documented recovery/passphrase model.
- Do not log secrets, DEKs, passphrases, pairing codes or attachment plaintext.

## 6. Immediate audit conclusion

The repository is a useful foundation, not a complete notification/reminder/task/document product. The strongest reusable parts are the service-owned SQLite boundary, authenticated IPC, SQLCipher/key vault, encrypted BlobStore, basic document services, pairing primitives, sync sequencing/conflict records and encrypted backup container.

The largest V1 gaps are the reminder scheduler/recurrence/delivery ledger, native Windows toasts, complete WPF workflows, task/calendar domain, Android product UI/local domain/notification handling, sync expansion and platform validation.
