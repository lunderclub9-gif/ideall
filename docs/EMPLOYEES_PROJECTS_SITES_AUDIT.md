# Employees, Projects & Construction Sites — implementation audit

**Branch:** `audit-and-foundation`  
**Baseline:** `5a0a52e1b6941fa087043611e2162897a549db97`

## Existing implementation confirmed

- Migration v6 creates employee, construction-site, project and project-team tables with foreign keys and logical-delete timestamps.
- Business services expose create/update/get/list/archive operations. Project teams are persisted transactionally.
- Authenticated named-pipe IPC exposes list/create/update/archive operations for employees, sites and projects, plus project-team reads.
- The current WPF shell has French employee and project lists and quick-create actions.

## Hardening added in this change

- Employee names have bounded lengths and non-empty email addresses are validated before persistence.
- Construction-site coordinates must be supplied as a pair and remain within geographic bounds.
- Project budgets must be finite and non-negative; currency codes, progress and date order are validated.
- Team assignment validates that the project is active, all assigned employees are active, member IDs are unique, and a non-empty team has exactly one leader.
- Team replacement remains transactional: validation occurs before existing membership is removed.

## Explicitly incomplete — do not report these modules as fully delivered

The current WPF screens remain quick-create/list surfaces, not complete profile editors. The following must still be implemented and verified before milestone sign-off:

1. Employee editor with all contact, emergency, bank/CCP, insurance, status and notes fields; profile photo selection, secure attachment/document add/open/export/print; update and archive actions; search, status filter and sortable columns.
2. Project editor with client/site/manager selectors, dates, DZD budget, status, progress and notes; update/archive; team assignment editor with leader selection.
3. Construction-site management screen with create/update/archive, address/city/postal code/map coordinates, search and sorting.
4. Typed IPC attachment operations scoped to employee/project/site records, with authorization and encrypted BlobStore persistence. The existing document attachment API is document-scoped and must not be misrepresented as entity-scoped attachment support.
5. End-to-end IPC tests for every new operation, WPF runtime verification on Windows 11, keyboard/accessibility review, and print/export validation.

## Verification boundary

This change is committed to the feature branch only. No Windows WPF runtime or MSI verification is claimed unless a Windows CI run records it. Run:

```powershell
dotnet restore Ideal.slnx
dotnet build Ideal.slnx --no-restore
dotnet test tests/Ideal.Tests/Ideal.Tests.csproj --no-restore
```
