# Employees, Projects & Construction Sites — implementation audit

**Branch:** `audit-and-foundation`  
**Baseline:** `5a0a52e1b6941fa087043611e2162897a549db97`

## Existing implementation confirmed

- Migration v9 creates employee, construction-site, project and project-team tables and adds construction-site status/progress with foreign keys and logical-delete timestamps.
- Business services expose create/update/get/list/archive operations. Project teams are persisted transactionally.
- Authenticated named-pipe IPC exposes employee/site/project CRUD and project-team reads/writes.
- The main dashboard opens a dedicated French WPF management window for employees, projects and construction sites.

## Hardening added in this change

- Employee names have bounded lengths and non-empty email addresses are validated before persistence.
- Construction-site coordinates must be supplied as a pair and remain within geographic bounds.
- Project budgets must be finite and non-negative; currency codes, progress and date order are validated.
- Team assignment validates that the project is active, all assigned employees are active, member IDs are unique, and a non-empty team has exactly one leader.
- Team replacement remains transactional: validation occurs before existing membership is removed.

## Implemented in the current branch

- A dedicated French WPF management window is now linked from the main dashboard.
- Employee profile editor covers identity, job, contact, emergency contact, bank/CCP, insurance, status, photo-blob reference and notes, with create/update/archive, search, status filter and sortable grid columns.
- Construction-site editor covers name, address, city, postal code, coordinates, status and progress, with create/update/archive, search, status filter and sortable grid columns.
- Project editor covers client/site/manager IDs, dates, budget/currency, status, progress and notes, with create/update/archive, search, status filter and sortable grid columns.
- Project team editor supports active employee selection, role editing and leader selection. IPC writes are validated transactionally.

## Still incomplete — do not report the milestone as fully delivered

1. The entity-scoped attachment service and authenticated IPC endpoints support encrypted add/list/download/delete for employees, projects and sites. The WPF screens now provide file pickers, download/save and delete controls.
2. Image attachments (.jpg/.jpeg/.png) added to an employee profile automatically update its photo blob reference. Employee image attachments are previewed in the profile. Camera capture is not implemented.
3. Client/site/manager references in the project editor are currently entered as IDs, not friendly searchable selectors.
4. Windows 11 WPF runtime verification, keyboard/accessibility review, friendly searchable client/site/manager selectors, and a dedicated in-app PDF viewer/direct print dialog remain outstanding. End-to-end IPC coverage for team assignment, entity attachments and construction-site status/progress is included in CI.

## Verification boundary

This change is committed to the feature branch only. No Windows WPF runtime or MSI verification is claimed unless a Windows CI run records it. Run:

```powershell
dotnet restore Ideal.slnx
dotnet build Ideal.slnx --no-restore
dotnet test tests/Ideal.Tests/Ideal.Tests.csproj --no-restore
```


## Document interaction in WPF

- Attachments can be added from a file picker (5 MB maximum), downloaded to a chosen path, deleted, or opened in the operating system's default application. Printing is then available from that associated application.
- JPEG/PNG attachments automatically become the employee photo reference and are rendered in the employee profile.
- A dedicated in-app PDF viewer and direct print dialog are not included; the operating-system default viewer is used.


## Automated verification (latest confirmed CI)

- Build: passed.
- Tests: **71 passed, 0 failed, 0 skipped**, including employee/project/team/attachment IPC and construction-site status/progress persistence.
- Phase 1 verification: passed.
- C# localization source check: passed.
- The CI run compiles WPF for Windows targeting on Linux; it does not replace a real Windows 11 runtime/installer test.


## Construction-site lifecycle

Migration v8/v9 adds `status` (`planned|active|paused|completed`) and `progress` (0–100) to construction sites. The service validates both values and supports status-filtered search. WPF exposes status/progress fields and filters; IPC create/update/list carries them. Service and IPC tests verify updates, filters and persistence.


## Subsequent business modules

Contracts, finance, fleet and calendar implementation is documented in [CONTRACTS_FINANCE_FLEET_CALENDAR.md](CONTRACTS_FINANCE_FLEET_CALENDAR.md). Schema migrations v10–v13 add contract lifecycle/numbering, VAT-aware invoices and payments, fleet assets/expenses, and persistent business reminders/notifications. These modules have authenticated IPC and French WPF screens. Their tests are part of the current CI suite; consult the latest workflow before reporting pass counts.
