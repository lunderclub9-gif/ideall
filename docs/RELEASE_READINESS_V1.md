# IDEAL V1 — Release Readiness

**Current decision:** NOT RELEASE READY  
**Working branch:** `notification-system-v1`  
**Last audited base:** `7faf5aad09f01d736d61108ad9909550a1eac3fb`

## Release gate

| Gate | Current state | Required evidence |
|---|---|---|
| Git isolation | PASS | Work occurs on notification-system-v1; main untouched |
| Scope separation | PARTIAL | Legacy ERP code remains; V1 navigation must focus only on reminders/tasks/calendar/documents/devices/settings/backups |
| CI baseline | FAIL → fix committed, pending rerun | Green GitHub Actions run after commit f219092 |
| .NET restore/build/test | NOT VERIFIED on new head | Fresh CI build and full test run |
| Reminder CRUD | NOT READY | CRUD/archive/delete/search/filter tests |
| Recurrence/time zones | NOT READY | Deterministic recurrence and DST/month-end/leap-year tests |
| Scheduler restart recovery | NOT READY | Persistent scheduler integration tests |
| Duplicate notification prevention | NOT READY | Durable idempotency/ack tests across restarts/devices |
| Windows native toast | NOT VERIFIED | Real toast on Windows 10 and 11, including click/actions with WPF closed |
| Windows service/IPC security | PARTIAL / NOT VERIFIED | Windows service, ACL/SID, owner account and negative authorization tests |
| Tasks | NOT READY | CRUD/history/attachment/reminder association tests |
| Calendar | NOT READY | Month/week/day real DB query tests |
| Documents and attachments | PARTIAL | Existing document services/BlobStore; full UI, preview/export/print and reminder/task links remain |
| Android UI | NOT READY | French functional app screens and build |
| Android native notifications | NOT VERIFIED | Physical device permission, reboot and action tests |
| Pairing and sync | PARTIAL | Server primitives exist; Android pairing, entity coverage, revocation and attachment transfer need proof |
| Backup/restore | PARTIAL | Container and smoke tests exist; 30-day schedule, USB automation and clean replacement-PC restore need verification |
| Automatic updates | NOT READY | Signed GitHub Release manifest/package, staged update and rollback tests |
| Installer | NOT VERIFIED | Windows clean-machine MSI install/uninstall/upgrade |
| French UX | PARTIAL | Full WPF and Android UI review required |
| 4 GB RAM performance | NOT VERIFIED | Measured cold start, idle/peak memory and scheduler load on target hardware |
| Data preservation | REQUIRED | Upgrade/restore tests with real prior schema and existing attachments |

## CI finding

The most recent audit branch CI run failed in the Build step due to malformed C# in `tests/Ideal.Tests/IpcTests.cs`. Commit `f2190920f3ea8338258c1655fed2a20b60ab569c` corrects the malformed JSON initializer on the new branch. This is a source correction, not a verified green build. Await a new CI run.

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
