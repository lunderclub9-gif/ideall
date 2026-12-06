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
| CI baseline | FAIL / rerun pending | Latest audit branch build passed but test step failed (77 passed, 5 failed); V1 merge commit run must complete green |
| .NET restore/build/test | NOT VERIFIED on new head | Fresh CI build and full test run |
| Reminder CRUD | PARTIAL | One-time create/update/list/archive and snooze/complete IPC exist; delete/restore, priority/category/labels and comprehensive tests remain |
| Recurrence/time zones | PARTIAL | RRULE subset calculator and DST policies are implemented and unit-tested; WPF/Android editing, full timezone migration behavior and scheduler integration tests remain |
| Scheduler restart recovery | PARTIAL | Server scheduler materializes a 30-day catch-up / 90-day look-ahead window idempotently; native delivery recovery is not implemented |
| Duplicate notification prevention | PARTIAL | Unique occurrence key prevents duplicate materialization; no per-device native-delivery ledger or acknowledgement |
| Windows native toast | NOT READY / NOT VERIFIED | Current tray process shows only service-down balloon; native reminder toast host and activation absent |
| Windows service/IPC security | PARTIAL / NOT VERIFIED | Windows service, ACL/SID, owner account and negative authorization tests |
| Tasks | PARTIAL | Task schema/service/history, authenticated IPC and WPF tab exist; Android support, task attachment UI, full calendar projection and CI verification remain |
| Calendar | PARTIAL | Bounded event list and WPF agenda tab exist; true month/week/day views and calendar tests absent |
| Documents and attachments | PARTIAL | Existing document services/BlobStore; full UI, preview/export/print and reminder/task links remain |
| Android UI | NOT READY | MainActivity remains a static “IDEAL Companion” label; no V1 reminder/task screens |
| Android native notifications | NOT READY / NOT VERIFIED | No notification channel/permission/action implementation found |
| Pairing and sync | PARTIAL | Server primitives exist; Android pairing, entity coverage, revocation and attachment transfer need proof |
| Backup/restore | PARTIAL | Container and smoke tests exist; 30-day schedule, USB automation and clean replacement-PC restore need verification |
| Automatic updates | NOT READY | Signed GitHub Release manifest/package, staged update and rollback tests |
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
