# IDEAL V1

IDEAL V1 is a local-first Windows notification, reminder, task, calendar and document management application with an Android companion. **It is not an ERP.** Existing legacy business modules remain in the repository for compatibility but are hidden from the V1 desktop navigation and are out of scope for new V1 work.

## Product direction

- French user interface.
- Windows is the authoritative local server.
- WPF desktop application communicates with the server only through authenticated local IPC.
- SQLite is the persistent local database.
- Android companion pairs directly with the Windows server and synchronizes supported data over authenticated mTLS.
- Encrypted local document/attachment storage and encrypted backups.
- No mandatory cloud account, paid API, subscription or AI feature.

## Current implementation status

Implemented foundations include one-time and recurring reminder persistence, timezone-aware recurrence calculation, an idempotent recurring occurrence materializer, reminder history/dismissal, task CRUD/history, WPF reminder/task/dashboard screens, Android document companion/pairing/sync, removable-drive backup support, restore tooling and signed update-manifest verification.

IDEAL V1 is **not release-ready**. Native Windows toast delivery, Android reminder/task workflows and native Android notifications, full month/week/day calendar views, reminder/task synchronization, device revocation, attachment UI/resumable transfer, complete backup management UI, updater rollback, and real Windows/Android hardware validation remain open.

## Repository structure

- src/Ideal.Desktop — French WPF desktop application.
- src/Ideal.Server — Windows local server, authenticated IPC and background schedulers.
- src/Ideal.Data — SQLite migrations, reminder/task/document services and encrypted storage.
- src/Ideal.Contracts — IPC DTOs.
- src/Ideal.Tray — per-user tray process.
- src/Ideal.Backup — encrypted backup and restore support.
- src/Ideal.Updater — signed update-manifest verification and update helper.
- android/ — Android companion.
- installer/ — Windows MSI packaging.
- docs/ — scope, audit, implementation plan and release gates.

## Build and test

PowerShell:

    dotnet restore Ideal.slnx
    dotnet build Ideal.slnx --configuration Release
    dotnet test tests/Ideal.Tests/Ideal.Tests.csproj --configuration Release

Android debug build:

    cd android
    gradle :app:assembleDebug

## Engineering documents

- [V1 product scope](docs/PRODUCT_SCOPE_V1.md)
- [Repository and implementation audit](docs/NOTIFICATION_SYSTEM_AUDIT.md)
- [Implementation plan](docs/IMPLEMENTATION_PLAN_V1.md)
- [Release readiness gates](docs/RELEASE_READINESS_V1.md)

## Git safety

Active V1 development is on notification-system-v1. Do not work directly on main, do not force-push, and do not merge V1 into main without explicit authorization.
