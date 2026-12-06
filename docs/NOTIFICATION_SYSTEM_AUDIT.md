# IDEAL V1 — Repository and Implementation Audit

**Audit date:** 2026-12-06  
**Repository:** `lunderclub9-gif/ideall`  
**Audit branch reviewed:** `audit-and-foundation`  
**New work branch:** `notification-system-v1`  
**Baseline on main:** `1a04d44845b4892561b1c31516b42134279802f7`  
**Audit branch head at follow-up review:** `261fccfb5581ada3085a4cd66bb2d912fbbea769`  
**V1 branch merge commit:** `609e2c83369b3766d7504698f3201e5c958c326b`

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
| Entity attachments | Partial | EntityAttachmentService now supports reminder/task owners; migration 15 extends the owner constraint while preserving existing attachment rows. WPF reminder/task attachment pickers and resumable sync remain missing |
| Reminder rule/occurrence tables | Partial | ReminderService can create/list rules, add/list occurrences, complete and snooze |
| Reminder editing/archive/deletion | Partial | CalendarService supports manual reminder create/update/archive; hard delete/recovery is not exposed |
| Recurrence calculations | Missing | RRULE remains stored as text; current calendar creation writes `ONCE`; no recurrence parser/materializer found |
| Reminder scheduler | Partial | New server ReminderScheduler materializes recurring occurrences every minute with a 30-day catch-up / 90-day look-ahead window; it does not deliver native notifications or acknowledge device delivery |
| Duplicate delivery prevention | Partial | Migration 14 adds a unique occurrence key and recurring materialization is idempotent across repeated scheduler passes; no delivery-attempt ledger, per-device idempotency or toast acknowledgement |
| Overdue/upcoming/history queries | Partial | CalendarService supports bounded date-range events and notification inbox; dedicated overdue/upcoming/history semantics are absent |
| Windows native reminder toasts | Missing | Ideal.Tray only checks server health and shows a service-down balloon; persistent DB notifications are not native reminder toasts |
| Toast deep-link/actions | Missing | No reminder activation/action integration found |
| WPF reminder screens | Partial | French Agenda & rappels view, one-time reminder editor, notification inbox, completion/snooze/dismiss actions and a V1 dashboard are wired to real IPC/database data; no true month/week/day grid or full recurrence editor |
| Tasks | Partial | Migration 15 adds task/task_history; TaskService supports CRUD, complete, archive, soft delete/restore, priority/category/reminder association and history; authenticated IPC and a French WPF tab are wired. Android task storage/UI and full task calendar projection remain missing |
| Calendar | Missing | No calendar UI/query service found |
| Android app shell | Placeholder | MainActivity displays static text |
| Android local reminder/task data | Missing | Room currently persists documents and sync operations; no reminder/task entities, DAOs or lifecycle workflows found |
| Android sync client | Partial | WorkManager schedules periodic mTLS document sync and preserves local operations/conflicts; reminders, recurrence, tasks and resumable encrypted attachment transfers are not synchronized |
| Device pairing | Partial | Pairing service/IPC and certificate issuance exist; end-to-end Android pairing UX is absent |
| Device revocation UI | Missing / unverified | Device registration and device records exist; owner-facing revocation workflow and immediate client-side invalidation are not proven |
| Attachment sync | Missing/partial | Existing sync payload is document-focused; resumable encrypted blob transfer not found |
| Conflict detection | Partial | Server revision/baseRev conflict records exist; conflict resolution UI and convergence tests absent |
| Backup container | Partial/implemented code | IDB2 encrypted/signed incremental backup and legacy IDB1 read path exist |
| Backup daily scheduling | Implemented in code; runtime unverified | BackupScheduler performs daily/catch-up backups and copies verified encrypted backups to detected removable external targets with retention |
| Backup restore | Partial / CI-verified on Linux | CLI verify/restore workflows and blob-chain restore exist; CI performs a replacement-directory restore, but a real Windows replacement-PC drill remains unverified |
| Automatic Windows updates | Partial | Ed25519-signed manifest verifier, signing CLI, GitHub Releases downloader, SHA-256/size checks and MSI helper exist; updater is disabled until update-public-key.txt is provisioned and rollback is not implemented |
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

The repository is a useful foundation, not a complete notification/reminder/task/document product. Follow-up commits on `audit-and-foundation` add a persistent one-time reminder/editor path, a bounded calendar-events query, a database notification inbox, business-deadline generation and a WPF agenda tab. These are partial implementations, not a recurrence engine or native notification delivery system.

The strongest reusable parts remain the service-owned SQLite boundary, authenticated IPC, SQLCipher/key vault, encrypted BlobStore, document services, pairing primitives, sync sequencing/conflict records and encrypted backup container. The largest V1 gaps are recurrence/time-zone correctness, a durable scheduler and delivery ledger, Windows native toasts, true month/week/day calendar, tasks, Android product UI/local domain/native notifications, entity sync expansion, resumable attachment transfer and platform validation.

## 7. Follow-up review of the six newer calendar commits

The audit branch advanced from `7faf5aa` to `261fccf` while the V1 branch was being initialized. The six commits were preserved in `notification-system-v1` by a two-parent merge commit (`609e2c8`); no main merge occurred.

Observed additions:
- Migration 13 adds reminder source metadata and a persistent `notification` table.
- `CalendarService` creates, updates, lists and archives one-time manual reminders; it creates linked occurrences and unread inbox rows transactionally.
- It exposes date-range events, notification inbox/read, occurrence complete and snooze.
- `RefreshBusinessReminders` creates idempotent contract, invoice and fleet deadline reminders using a unique source/event index.
- Authenticated IPC exposes `calendar.*` operations.
- A French WPF agenda/rappel editor and persistent notification inbox were added.

Limitations still visible in code:
- No recurring rule calculation; `ONCE` is currently used for new manual/system reminders.
- No background scheduler dispatches notifications when their due time arrives.
- Notification rows are inbox records only; no Windows toast API is called.
- The UI refresh action generates business deadlines; there is no independent timer/worker for that generation.
- No task entity or month/week/day calendar projection exists.
- No dedicated CalendarService tests were present in the inspected test tree.
- The business deadline generator creates each source/event only once; it does not yet reconcile changed source due dates or restore archived generated reminders.

Latest `audit-and-foundation` CI build passed, but its test step failed (77 passed, 5 failed). The new V1 merge commit has a separate CI run in progress; do not infer success until it completes.



## 8. Phase 1 implementation additions on notification-system-v1

- Migration 14 adds timezone, priority, category, labels, archive metadata, stable occurrence keys, notification delivery-state fields and reminder history.
- `RecurrenceRule` validates a bounded RRULE-inspired subset: daily, weekly, monthly, yearly, interval, BYDAY, COUNT and UTC UNTIL.
- `RecurrenceCalculator` calculates occurrences from local wall-clock time in a supplied time zone. Invalid DST wall times advance to the first valid minute; ambiguous fall-back times choose the earlier UTC instant.
- `CalendarService.CreateRecurring` persists recurring rules; `MaterializeRecurringOccurrences` creates unique occurrences and inbox rows without duplicates.
- `ReminderScheduler` runs in the Windows server lifecycle, materializing a 30-day catch-up and 90-day look-ahead window every minute.
- Automated recurrence and calendar lifecycle tests were added. They remain subject to the latest CI result.

The scheduler currently materializes persistent records only. It is not a Windows toast delivery engine. Recurrence timezone/priority/category fields are persisted but are not yet exposed in the WPF editor or Android app.


## 9. Task domain milestone

- Migration 15 creates `task` and `task_history`, with reminder association and lifecycle timestamps.
- `TaskService` implements create/update/list/get/complete/archive/soft-delete/restore/history.
- Authenticated IPC exposes `task.*` operations; the server wires one TaskService instance.
- EntityAttachmentService accepts `reminder` and `task` owner types; existing attachment records are copied into the expanded owner table during migration.
- A French WPF “Tâches” tab is connected to the IPC for listing, editing, completion, archive, restore and soft deletion.
- Unit and IPC tests were added; verify latest CI before declaring them passing.

The task UI is currently a tab in the legacy business window, not yet the final clean V1 navigation shell. The task module is not yet synced to Android, and task attachment selection is not yet exposed in WPF.


## 10. Latest platform foundation integrated from audit-and-foundation

The V1 branch now includes the latest audited platform commits (two-parent merge commit `19fa8fc8a6a5497243492ed1ebff18e81fc0d482` and installer follow-up merges `f63ea398215541c4c11599a01731fff34ea79079` and `82bcf67075945026cf9a19a94e957cdfafeadeaa`) and conflict-resolution commits.

- Android: French Compose companion document UI; Room/SQLCipher local database; Android Keystore-backed pairing storage; TLS-pinned pairing claim; mTLS sync client; WorkManager periodic sync. It is not yet a reminder/task companion and has no Android notification channel/permission/action implementation.
- Windows pairing: server claim endpoint, one-time pairing session, server fingerprint and CA certificate exchange, desktop pairing dialog and Android pairing flow. Physical multi-device and revocation tests remain.
- Backup: verified encrypted backups can be copied to removable external targets; restore CLI and blob-chain recovery are included. CI-level restore is not equivalent to a Windows replacement-PC drill.
- Updates: Ed25519 manifest verification, key-generation/signing CLI, GitHub Releases artifact download and package size/hash checks exist. Trust-key provisioning, rollback and signed installer release validation remain open.
- Tray: unread reminder rows are surfaced in a per-user tray process with balloon tips. This is not native Windows toast delivery; no click-to-open reminder or toast actions are verified.

The V1 branch therefore has more platform foundation than the original audit snapshot, but the central acceptance gaps remain native notifications, reminder/task sync, Android reminders/tasks, complete calendar views, and Windows/Android runtime testing.


CI evidence: [GitHub Actions run 47585698950](https://github.com/lunderclub9-gif/ideall/actions/runs/47585698950). This is build/test evidence only; it does not constitute native Windows toast verification, physical Android pairing/notification testing, USB hardware testing or Windows replacement-PC recovery testing.


## 11. V1 desktop navigation and dashboard

The WPF shell now presents Tableau de bord, Rappels, Calendrier, Tâches, Documents, Appareils, Paramètres and Sauvegardes actions. The dashboard reads real calendar events and open tasks from IPC, showing today's reminders, overdue reminders, upcoming reminders and pending tasks alongside document/device/sync/backup status. Legacy ERP tabs are hidden in the desktop UI while their code and data remain preserved. The old operational window now exposes only the V1 agenda/reminder and task tabs.

Known UI limitations: Rappels and Calendrier currently open the same agenda/list view rather than distinct reminder and month/week/day calendar experiences; Appareils opens the pairing flow but does not yet provide a device list/revocation console; Sauvegardes creates a backup but does not yet provide a full restore/verification manager; Paramètres currently controls only tray auto-start. Documents CRUD exists, but reminder/task attachment pickers, full previews and print/export UI remain incomplete.


Latest installer follow-up: the MSI now uses an all-users Start Menu shortcut under ProgramData, the build/release workflows agree on the x64 MSI output path, and the finance service supplies a DZD fallback for nullable persisted currency. The MSI release workflow remains manual and signing secrets/public-key repository configuration are not verified.


Current V1 CI artifacts from [run 47587376728](https://github.com/lunderclub9-gif/ideall/actions/runs/47587376728): `ideal-windows-msi` (101,019,130 bytes) and `ideal-companion-debug-apk` (15,036,981 bytes). Both are build artifacts only. The MSI has not been installed/repair/upgrade/uninstalled on a real Windows machine; the APK has not been paired or tested on a physical Android device.
