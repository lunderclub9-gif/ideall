# IDEAL V1 — Product Scope

**Status:** Approved development scope  
**Target branch:** `notification-system-v1`  
**Product identity:** French-first, offline-first notification, reminder, task, calendar and document manager  
**Explicit exclusion:** IDEAL V1 is not an ERP.

## 1. Product objective

IDEAL V1 helps one owner manage personal and operational reminders, lightweight tasks, a calendar, documents and encrypted attachments. Windows is the local authority. Paired Android devices are companions that work offline and synchronize when a secure connection to the Windows server is available.

No mandatory cloud, subscription, AI, paid API or external identity provider is permitted.

## 2. In-scope domains

### 2.1 Reminders

A reminder has a stable ID, title, description, due instant, time-zone identifier, priority, category/labels, lifecycle state, recurrence definition, optional snooze instant, optional document/task associations and audit timestamps.

Required lifecycle: create, update, archive, delete with recoverable policy, complete, dismiss, snooze and history.

Required schedule types: one-time; daily, weekly, monthly and yearly recurrence; custom interval; start and optional end bounds. Recurrence must be deterministic and idempotent. A materialized occurrence must have a unique key derived from reminder ID + schedule revision + intended occurrence instant. Restart/reconnect must not create a second delivery for the same occurrence.

Missed-reminder policy: after service downtime, due occurrences are materialized once and marked overdue. The product must not silently send a burst of stale notifications. The owner can configure a catch-up window; outside that window, occurrences remain visible in overdue/history without automatic toast delivery. The initial default should be conservative and documented.

### 2.2 Windows notifications

Use genuine Windows 10/11 toast notifications from the interactive user-session process. A Windows service cannot directly display a toast in the user's session. The server owns the due queue and delivery ledger; a per-user notification host obtains authenticated pending deliveries over IPC and acknowledges actions/delivery. Closing the WPF window must not stop the notification host.

A notification click must deep-link to the reminder. Snooze/complete actions are available only where the Windows toast activation model and installed app identity support them. No balloon-tip or in-app banner is accepted as a substitute for native toasts.

### 2.3 Android companion

French UI, offline reminder/task/document views, local encrypted storage, native Android notifications, notification permission handling, device pairing, secure sync and explicit sync status. WorkManager may be used for deferrable background sync; exact alarms must be requested only when the product feature requires them and Android policy permits them. Do not promise delivery if notifications are denied, background execution is restricted, the device is force-stopped, or the Windows authority is unreachable.

### 2.4 Tasks

Lightweight tasks only: title, description, due date/time, priority, category, optional attachment, optional reminder link, lifecycle state and completion history. No employees, timesheets, job costing, assignments, procurement or ERP project workflow.

### 2.5 Calendar

Month/week/day views backed by real reminder and task records. Date navigation, quick creation, overdue/upcoming indicators and category/priority filters. Calendar is a projection of persisted records, not a separate fake/demo data store.

### 2.6 Documents and attachments

Create/edit/archive/search documents; folders/categories; common office and image formats; attach to reminders/tasks; encrypted content-addressed BlobStore; integrity checks; safe deletion/recovery; download/export/print; preview only for formats with a supported safe renderer. DOCX/XLSX preview may use a read-only conversion/OS handler; do not embed an untrusted active-content browser.

## 3. Cross-cutting requirements

- Windows server is the single authority for shared records and sequence assignment.
- WPF never references or opens SQLite; all business operations use authenticated IPC.
- SQLite remains encrypted at rest; attachments and backups remain encrypted.
- All timestamps are UTC instants plus explicit IANA/Windows time-zone identifiers where wall-clock recurrence matters.
- Offline edits are queued with stable operation IDs; retries are idempotent.
- Server-side tombstones preserve deletion through sync.
- Multiple paired devices are supported; revocation takes effect on the server.
- Conflicts are surfaced, never silently overwritten. Windows-authoritative conflict policy is documented and testable.
- French is the entire user-facing language for V1.
- Target 4 GB RAM Windows systems; avoid heavy UI/runtime dependencies.

## 4. Navigation

1. Tableau de bord
2. Rappels
3. Calendrier
4. Tâches
5. Documents
6. Appareils
7. Paramètres
8. Sauvegardes

Every visible control must be connected to a persisted operation or be clearly non-interactive explanatory text. No demo records or success messages before server acknowledgement.

## 5. Existing code preservation

The repository already contains clients, suppliers, employees, construction sites, projects, contracts, invoices and fleet-related code from earlier development. These are legacy/out-of-scope modules for V1. Do not add new ERP capabilities, expand those workflows, or remove existing code/data as part of this scope conversion. Hide or de-emphasize those screens from the V1 navigation only after safe compatibility review. Existing schema and data remain intact.

## 6. Non-goals

No accounting, inventory, purchasing, payroll, employee management, suppliers, vehicles, contract/invoice workflow, CRM, construction-site management, AI, cloud relay, hosted push service or multi-tenant SaaS in V1.

## 7. Release principle

A compiled project is not a release. Windows toast behavior, Android notifications, clean installation, sync recovery, backup restore and data preservation each require platform-appropriate evidence. Unknown or hardware-dependent behavior remains marked **UNVERIFIED**.
