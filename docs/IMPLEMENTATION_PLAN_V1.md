# IDEAL V1 — Implementation Plan

**Working branch:** `notification-system-v1`  
**Rule:** no merges to `main`; commit meaningful milestones to this branch.

## Guiding constraints

1. Preserve existing code, schema history and user data.
2. Freeze legacy ERP feature development; do not add ERP modules.
3. Keep Windows as the shared-data authority.
4. Keep WPF isolated from SQLite through authenticated IPC.
5. Prefer existing dependencies and abstractions; add dependencies only with a documented reason.
6. French-only user-facing UX.
7. Mark platform-specific work unverified until tested on its target OS/device.
8. A green build is necessary but not sufficient for release.

## Phase 0 — Audit, scope and branch safety

- [x] Inspect repository metadata, branches, commits, PRs, root structure and solution projects.
- [x] Compare main and audit-and-foundation; record 52 commits ahead / 0 behind.
- [x] Create notification-system-v1 from audit-and-foundation.
- [x] Inspect current WPF, tray, Android shell, migrations, reminder service, sync and backup code.
- [x] Record CI compile failure and repair the malformed IPC test initializer.
- [x] Create scope, audit, plan and release-readiness documents.
- [ ] Re-run CI and establish a clean baseline before feature changes.
- [ ] Perform a local full-tree build/test and Windows/Android capability check.

## Phase 1 — Reminder domain, persistence and scheduler

- Define reminder, recurrence, occurrence, delivery attempt and reminder history records.
- Add forward-only migration(s); never modify old migration SQL.
- Add title/description, priority, categories/labels, timezone, associations and lifecycle state.
- Implement create/read/update/archive/delete, complete/dismiss/snooze, search/filter/sort.
- [x] Implement deterministic recurrence calculation for daily/weekly/monthly/yearly/custom intervals (RRULE subset, interval, BYDAY, COUNT/UNTIL, DST policy).
- [x] Use occurrence uniqueness keys and transactionally materialize due occurrences.
- [x] Add recurring-occurrence materializer scheduler with restart catch-up window.
- [ ] Add durable native-delivery dispatch/acknowledgement state and device-level deduplication.
- [x] Add tests for DST gaps/ambiguity, monthly end-of-month, leap years, count/until and repeated materialization.
- [ ] Add timezone-change, late-wake-up and native-delivery crash-recovery integration tests.

## Phase 2 — Windows UI and native notifications

- Replace legacy-first navigation with V1 French navigation while preserving legacy data and code.
- Implement reminder list, detail/editor, filters, priority, categories, recurrence, history and overdue/upcoming states.
- Add a user-session notification host; service remains scheduler/authority only.
- Implement Windows 10/11 toast registration, activation, deep links and action callbacks.
- Ensure tray/notification host starts with the owner session and works when WPF closes.
- Verify native toast on Windows 10 and Windows 11; do not infer from Linux builds.

## Phase 3 — Recurrence, snooze and delivery reliability

- Complete snooze state transitions and re-queue semantics.
- Distinguish completed, dismissed, snoozed, overdue and expired.
- Persist delivery idempotency by occurrence/device/channel.
- Ensure service restarts, app restarts, retries and paired devices do not duplicate user-visible delivery.
- Define policy for multiple devices and primary Windows notification host.
- Add fault-injection tests for process termination between display and acknowledgement.

## Phase 4 — Tasks and calendar

- [x] Add task schema, domain service, IPC contracts and audit history.
- [x] Add task-to-reminder association and generic encrypted attachment ownership.
- [ ] Add WPF attachment picker and sync the task/attachment domain to Android.
- [x] Implement task CRUD, completion, archive, soft delete/restore, due/priority/category filters.
- Build month/week/day calendar projections from persisted reminder/task data.
- Add quick create, navigation, overdue/upcoming and filters.
- Test query boundaries, DST and recurrence projection.

## Phase 5 — Document and attachment integration

- Complete document/folder/category/search workflows over IPC.
- Connect documents to reminder/task records using stable relationship tables.
- Reuse encrypted BlobStore and entity attachment infrastructure.
- Add preview/download/export/print and safe deletion/recovery.
- Add integrity scans for missing, corrupt and orphaned blobs.
- Test large files, interrupted writes, ref-count correctness and backward-compatible blob migration.

## Phase 6 — Android companion and native notifications

- [x] Add French Compose document companion and encrypted Room local storage.
- [ ] Complete reminder/task/document screens and full V1 navigation.
- Add Room entities/DAOs and encrypted offline persistence.
- Implement notification channels, runtime POST_NOTIFICATIONS permission and notification actions.
- Use exact alarms only where justified and permission-approved; otherwise schedule best-effort work.
- Add reboot rescheduling, battery restriction education and visible last-sync state.
- Build APK and run instrumentation/device tests on supported Android versions.

## Phase 7 — Secure pairing and bidirectional synchronization

- Implement Android pairing UI and certificate/private-key storage using Android Keystore.
- Add manual server address, TLS identity verification and mTLS.
- [ ] Extend sync to reminders, recurrence rules, occurrences, tasks, documents and tombstones; current implementation syncs documents only.
- Implement per-entity operation IDs, sequence cursors, base revisions and conflict presentation.
- Add resumable chunked encrypted attachment transfer with hash verification.
- Implement device list, revoke, last-seen and last-sync information.
- Test two or more Android devices, offline edits, duplicate retries, interrupted transfers and server restarts.

## Phase 8 — Backup and restore

- Confirm daily local backup runs once per calendar day and catches up after downtime.
- Retain 30 daily restore points according to a documented storage/retention model.
- [x] Add verified encrypted backup copy to detected removable external drives.
- Add manual backup, integrity verification, progress/status and explicit restore confirmation.
- [ ] Restore database and all encrypted blobs into a replacement Windows installation (CI replacement-directory restore exists; Windows drill pending).
- Never overwrite live data until backup verification and explicit confirmation succeed.

## Phase 9 — Automatic updates and installer

- Build signed Windows packages from GitHub Releases.
- [x] Add Ed25519 signed manifest verification and package hash/size checks.
- [x] Add CI job that builds and uploads the self-contained Windows x64 MSI from notification-system-v1.\n- [ ] Provision trusted public key in installer and verify real signed release installation.
- [ ] Stage update, stop service safely, preserve data, migrate with pre-migration backup and roll back binaries on failure.
- Separate updater from the service it updates.
- Add update UI/checks and user-visible release notes.
- Android version notice opens the normal approved installation flow; no silent APK installation.

## Phase 10 — Integration, security and performance

- Run unit/integration/upgrade/restore tests.
- Perform Windows 10/11 WPF, service, toast, SCM, ACL, DPAPI, installer and update tests.
- Perform Android permission, notification, reboot, battery, pairing, sync and attachment tests.
- Run 4 GB RAM performance and long-running scheduler tests.
- Review French localization, accessibility, keyboard navigation and all buttons.
- Complete threat model and data recovery drills.

## Definition of done for each milestone

- Code and migrations committed.
- Tests added and run; exact command and result recorded.
- Documentation reflects actual code, not intended behavior.
- CI result linked.
- Platform-dependent items explicitly marked verified or unverified.
- No changes to main and no destructive data/schema operation without backup and justification.


Latest full V1 CI success: run 47587376728 on 13548add. The run passed .NET build, 109 tests, Phase 1 verification, localization, Android APK and Windows MSI build/upload. Physical platform tests remain unchecked.
