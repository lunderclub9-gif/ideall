# IDEAL V1 — Release Readiness

**Current decision:** NOT RELEASE READY  
**Working branch:** `notification-system-v1`  
**Latest incorporated development head:** `261fccfb5581ada3085a4cd66bb2d912fbbea769`  
**V1 merge commit:** `609e2c83369b3766d7504698f3201e5c958c326b`

## Release gate

| Gate | Current state | Required evidence |
|---|---|---|
| Git isolation | PASS | Work occurs on notification-system-v1; main untouched |
| Scope separation | PARTIAL | Legacy ERP code remains; V1 navigation must focus only on reminders/tasks/calendar/documents/devices/settings/backups |
| CI baseline | GREEN on current V1 head | Run 47587376728 on commit 13548add passed .NET build, 109 tests, Phase 1 verification, localization check, Android APK build/upload and Windows self-contained MSI build/upload |
| .NET restore/build/test | NOT VERIFIED on new head | Fresh CI build and full test run |
| Reminder CRUD | PARTIAL | One-time create/update/list/archive and snooze/complete IPC exist; delete/restore, priority/category/labels and comprehensive tests remain |
| Recurrence/time zones | PARTIAL | RRULE subset calculator and DST policies are implemented and unit-tested; WPF/Android editing, full timezone migration behavior and scheduler integration tests remain |
| Scheduler restart recovery | PARTIAL | Server scheduler materializes a 30-day catch-up / 90-day look-ahead window idempotently; native delivery recovery is not implemented |
| Duplicate notification prevention | PARTIAL | Unique occurrence key prevents duplicate materialization; no per-device native-delivery ledger or acknowledgement |
| Windows native toast | NOT READY / NOT VERIFIED | Tray shows reminders using WinForms balloon tips, not native Windows toast notifications; activation and actions absent |
| Windows service/IPC security | PARTIAL / NOT VERIFIED | Windows service, ACL/SID, owner account and negative authorization tests |
| Tasks | PARTIAL | Task schema/service/history, authenticated IPC and WPF tab exist; Android support, task attachment UI, full calendar projection and CI verification remain |
| Calendar | PARTIAL | Bounded event list and WPF agenda tab exist; true month/week/day views and calendar tests absent |
| Documents and attachments | PARTIAL | Existing document services/BlobStore; full UI, preview/export/print and reminder/task links remain |
| Android UI | PARTIAL | French Compose document companion, encrypted Room storage, pairing UI and periodic mTLS sync exist; reminder/task screens remain absent |
| Android native notifications | NOT READY / NOT VERIFIED | No notification channel, POST_NOTIFICATIONS permission flow, reminder actions or device delivery tests found |
| Pairing and sync | PARTIAL | Windows/Android pairing and mTLS document sync are implemented in code; reminder/task sync, owner revocation, attachment transfer and physical device tests remain |
| Backup/restore | PARTIAL | Daily/catch-up scheduler, removable-drive copies, retention and verify/restore CLI exist; CI restore runs on Linux, but Windows replacement-PC and real USB tests remain |
| Automatic updates | PARTIAL | Ed25519 manifest signing/verification, GitHub release download and SHA-256/size verification exist; trust-key provisioning, rollback and real MSI update test remain |
| Installer | NOT VERIFIED | Windows clean-machine MSI install/uninstall/upgrade |
| French UX | PARTIAL | Full WPF and Android UI review required |
| 4 GB RAM performance | NOT VERIFIED | Measured cold start, idle/peak memory and scheduler load on target hardware |
| Data preservation | REQUIRED | Upgrade/restore tests with real prior schema and existing attachments |

## CI finding

The malformed IPC test initializer was corrected in the audit history and is included in the V1 branch. The latest audit branch CI run compiled successfully but failed during tests: 77 passed, 5 failed. The failures include IPC contract/finance operations, contract FK/update/search behavior, and an invoice validation exception-type mismatch. The V1 merge commit CI run is pending; do not claim a green baseline until its result is available.

## Platform evidence policy

- Linux build does not prove WPF, Windows Service Control Manager, Windows named-pipe ACL, DPAPI, or Windows toast functionality.
- Android source presence does not prove Gradle build, permission behavior, background scheduling or native notification delivery.
- Unit tests do not prove replacement-PC backup restore or real-world attachment recovery.
- Do not publish a “release-ready” claim until all required gates above are PASS or an explicitly documented non-critical limitation is accepted by the product owner.

## Release checklist

- [ ] CI green on the release candidate commit.
- [ ] All automated tests pass.
- [ ] Windows 10 native notification and action test evidence.
- [ ] Windows 11 native notification and action test evidence.
- [ ] Windows service restart and WPF-closed notification test.
- [ ] Android build and physical-device notification test.
- [ ] Android pairing, revocation, offline sync and attachment transfer test.
- [ ] DST, timezone, recurrence and missed-reminder policy tests.
- [ ] Backup integrity and replacement-PC restore drill.
- [ ] External USB/disk backup and retention test.
- [ ] Installer install/upgrade/uninstall test.
- [ ] Signed updater integrity and rollback test.
- [ ] French localization and accessibility review.
- [ ] 4 GB RAM performance review.
- [ ] Existing user data and legacy migration preservation verified.


## Newly observed partial calendar implementation

The latest incorporated commits add one-time manual reminders, update/archive, occurrence complete/snooze, a persistent notification inbox, date-range event queries, business deadline generation and a WPF agenda tab. They do not implement recurrence, due-time dispatch, Windows toast delivery, tasks, or month/week/day calendar views. The inbox is not a native notification system.


## Phase 1 implementation evidence

Migration 14, the recurrence parser/calculator, recurring occurrence materializer, and server-side periodic materialization loop are now present on the working branch. Automated tests cover daily/weekly/monthly/yearly schedules, DST edge cases, and repeated materialization. Native notification delivery remains unimplemented and no Windows/Android runtime verification has been performed.


## Task milestone evidence

Migration 15, TaskService, authenticated `task.*` IPC methods, and a French WPF task tab have been added. The tab supports list/edit/complete/archive/restore/soft-delete. Reminder association and encrypted attachment owner types are supported in the data layer. Android integration and WPF attachment selection are still not implemented; wait for latest CI before marking the automated tests green.


## Platform work now present but not release-verified

- Android has a French document companion, encrypted local Room database, Android Keystore pairing credentials, TLS-pinned pairing and WorkManager-based mTLS sync. It does not yet manage reminders/tasks or show native Android reminders.
- Windows pairing UI and server claim endpoint are integrated. No physical Android pairing test is claimed.
- BackupScheduler copies verified encrypted backups to removable drives and has restore CLI support. No physical USB or Windows replacement-PC restore is claimed.
- Signed update manifests and package integrity checks are implemented. The Windows updater remains disabled until the public trust key is provisioned; safe rollback is not yet implemented.
- The tray notification surface uses balloon tips. It does not satisfy the native Windows toast requirement.


## CI verification record

- [Run 47585698950](https://github.com/lunderclub9-gif/ideall/actions/runs/47585698950): .NET build passed; 109 automated tests passed; Phase 1 verification passed; French localization check passed; Android Gradle companion build passed and uploaded a debug APK artifact.
- The subsequent installer merge commit `f63ea398215541c4c11599a01731fff34ea79079` triggered a new run. Its result must be checked before treating that exact head as green.
- No Windows 10/11 runtime, native toast, physical Android device, USB drive, replacement-PC restore, or real updater installation test is claimed.


## Desktop shell status

The main WPF window now displays live today/overdue/upcoming reminders and open tasks, plus document/device/sync/backup status. It provides V1 navigation actions and hides legacy ERP tabs without deleting their code/data. Settings currently supports the per-user tray auto-start preference. Device management is limited to pairing, and backup management is limited to creating a backup from the UI; revocation and restore/verification UI remain release blockers.


Installer follow-up now includes the ProgramData all-users Start Menu shortcut, aligned x64 MSI artifact paths and the DZD fallback fix. No signed MSI has been published or installed in a Windows runtime test; release signing secrets and trust-key configuration remain unverified.


## Current V1 build artifacts

Successful current-branch run: [47587376728](https://github.com/lunderclub9-gif/ideall/actions/runs/47587376728).

- `ideal-windows-msi`: 101,019,130 bytes, self-contained Windows x64 MSI.
- `ideal-companion-debug-apk`: 15,036,981 bytes, Android debug APK.

These artifacts are available in the run's Artifacts section. They prove build/package generation only. No real Windows install/upgrade/uninstall, Windows native toast, Android pairing/notification, physical USB, or replacement-PC restore test has been performed.
