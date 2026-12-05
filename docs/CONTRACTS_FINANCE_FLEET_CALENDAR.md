# Contracts, Finance, Fleet and Calendar — implementation notes

Branch: `audit-and-foundation`  
Schema version: **13**

This document records the current implementation boundary. It is not a claim of production release readiness.

## 1. Contracts

Migration v10 adds a unique contract number, optional project/site relationships, and indexes. Contract numbers are generated as `CTR-YYYY-000001`; a unique partial index prevents reuse. `ContractService` supports create, update, get, search/filter/sort, and soft archive. It validates title, status, amount and date order. Client, project and construction-site foreign keys are enforced by SQLite.

Authenticated IPC methods:

- `contract.list`
- `contract.create`
- `contract.update`
- `contract.archive`

The encrypted entity attachment store now accepts `contract` owners. The French WPF workspace supports contract entry, status filtering, attachment add/open/download/delete, a FlowDocument preview, and Windows printing. To create a PDF, select **Microsoft Print to PDF** in the standard Windows PrintDialog.

## 2. Quotations and invoices

Migration v11 extends invoices with document type, unique invoice number, contract/project links and exact decimal text columns for HT, TVA rate, TVA amount and TTC. It adds invoice line and payment ledgers.

`InvoiceFinancialService` supports:
- quotation and invoice creation, update, search/filter, archive and issue;
- automatic `DEV-YYYY-000001` / `FAC-YYYY-000001` numbering, protected by a unique index;
- HT + configurable TVA = TTC calculations rounded to two decimal places using decimal arithmetic;
- default TVA rate 19%, stored locally and configurable from the French WPF screen;
- invoice line items that recalculate totals;
- partial payment records, payment history, paid amount and outstanding balance;
- rejection of negative values, invalid tax rates, invalid dates, payments on draft documents and overpayment.

Authenticated IPC methods are `finance.tax.get/set`, `finance.list/create/update/issue/archive`, `finance.line.add/list`, and `finance.payment.add/list`.

The WPF workspace provides quotation/invoice forms, line entry, payment entry, balances, tax settings and a document preview. PDF output uses the Windows PrintDialog with Microsoft Print to PDF.

## 3. Vehicles and equipment

Migration v12 adds `fleet_asset` and `asset_expense`, and extends encrypted entity attachments to `vehicle` and `equipment`.

`FleetAssetService` supports both asset types with create/update/get/list/filter/archive, registration or serial details, ownership type, owner, employee/project assignment, status, maintenance date, insurance expiry, technical inspection expiry, purchase date/value, notes, and expense history. Vehicle registration uniqueness is enforced by a database index. Asset documents use the encrypted BlobStore.

Authenticated IPC methods: `fleet.list/create/update/archive`, `fleet.expense.add/list`, plus the shared `entity.attachment.*` methods.

The French WPF Parc & matériel tab supports CRUD, search, asset type, assignment, deadlines, expenses and secure documents.

## 4. Reminders and calendar

Migration v13 adds source references to reminder rules and a persistent notification inbox.

`CalendarService` supports manual reminder create/update/archive, calendar event queries, notification listing/read state, complete and snooze actions. An idempotent deadline refresh creates linked reminders for:
- active contract end dates;
- issued/part-paid invoice due dates;
- vehicle/equipment maintenance, insurance and technical inspection dates.

Authenticated IPC methods: `calendar.refresh`, `calendar.rule.list/create/update/archive`, `calendar.events`, `calendar.notifications`, `calendar.notification.read`, `calendar.occurrence.complete/snooze`.

The WPF Agenda & rappels tab displays a date-range agenda, manual reminders, and unread notifications.

## Verification and remaining boundaries

- Latest confirmed CI at commit `1e4d4d0198d280b8d6f289150fa8156f9e915e81`: build passed, **83/83 tests passed**, Phase 1 verification passed, and source localization check passed. Tests cover contract numbering/relations/attachments, VAT arithmetic, line totals, partial payments, fleet assignments/expenses/attachments, reminder persistence, notification state and business deadline generation.
- Windows PDF output depends on the Microsoft Print to PDF feature being present and enabled on the target PC.
- The current agenda is a date-range agenda, not a month-cell calendar.
- Business reminders are materialized when the calendar is refreshed/opened; a dedicated background scheduler and native Windows toast delivery are not included yet.
- TVA is configurable, but the application does not determine the user's legal tax regime or replace accountant review.
- Invoice/quotation print layouts are operational summaries, not certified Algerian legal invoice templates.
- Friendly searchable client/project/site/employee selectors remain a UI refinement; some relationship fields currently accept record IDs.
- Android, synchronization, backup/restore automation, automatic updates, installer packaging and release readiness remain subsequent work.
- Physical Windows 11 printing/runtime and Android device/emulator validation must be performed on real target systems.
