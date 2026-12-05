# IDEAL — Master Project Specification v2.0

**Windows Central Server + Android Companion**

| Field | Value |
|---|---|
| Document status | Revised specification — supersedes "Improved Version" after audit |
| Version | 2.0 |
| Date | 2026-12-05 |
| Product | IDEAL — standalone company document management and reminder platform |
| Platforms | Windows 11 (desktop + background server), Android (companion) |
| Interface language | French (fr-FR) throughout, resource-based |
| Infrastructure cost | Zero mandatory recurring cost |
| Implementation status | **Not started.** No code exists. Implementation requires explicit owner authorization. |

**How to read this document.** Sections marked **[N]** are normative: an implementation that violates them is incorrect. Sections marked **[I]** are informative. Items marked **OWNER DECISION REQUIRED** must be resolved before the phase that depends on them.

**Changes from v1 (audit-driven):**

1. The desktop application no longer accesses the database. Single-writer rule (§2.3).
2. Remote connectivity is a capability with a documented matrix, not a guarantee (§9).
3. Backups are incremental, deduplicated encrypted snapshots with an explicit storage model (§8).
4. A recoverable key hierarchy makes restoration on a replacement PC possible (§7.2, §8.5).
5. Windows updates use a two-stage updater with versioned folders and rollback (§13).
6. The synchronization protocol is specified normatively (§5).
7. Effort realism, performance budgets and version-compatibility rules added (§16, §17).

---

# PART 0 — CONFIRMED PRODUCT DECISIONS (PRESERVED, UNCHANGED)

These decisions come from the owner and are **not** open to revision by the implementation:

| # | Decision |
|---|---|
| P-01 | IDEAL is a standalone application, independent of any other ERP or existing project. |
| P-02 | The entire user interface is in French. |
| P-03 | The Windows PC hosts the central server. |
| P-04 | Multiple Android devices connect to the same server. |
| P-05 | Infrastructure must be free; no mandatory subscriptions, no mandatory cloud. |
| P-06 | Full offline operation on Windows and Android. |
| P-07 | The Windows server starts automatically with Windows and outlives the desktop window. |
| P-08 | Automatic encrypted backup every day, 30-day retention. |
| P-09 | Architecture must be extensible without rebuilding the product or losing data. |
| P-10 | No QR code required for device pairing. |
| P-11 | One owner account initially. |
| P-12 | GitHub is used for source and releases only — never as database or sync server. |
| P-13 | No mandatory AI features. |
| P-14 | Target hardware includes a Windows 11 PC with 4 GB RAM. |

Decisions **D-01 … D-12** in §18 are new; they resolve ambiguities and require owner approval.

---

# PART 1 — PRODUCT DEFINITION

## 1.1 Purpose **[I]**

IDEAL helps a company store, organise, retrieve and monitor its important documents, contracts, invoices, administrative records, vehicle documents and related deadlines, and reminds the owner before deadlines are missed.

## 1.2 In scope for MVP **[N]**

1. Document repository with folders, categories, custom fields, attachments, versions, archive and trash.
2. Business modules: contracts, invoices (tracking, not accounting), vehicles, clients, suppliers.
3. Reminders with configurable lead times, recurrence, snooze, completion and history.
4. Calendar (month/week/day) and dashboard.
5. Global search over filenames, metadata, custom fields and document text where extractable.
6. Print and export.
7. Windows desktop application (French) + Windows background server.
8. Android companion application (French) for at least two devices.
9. Bidirectional synchronisation with conflict detection and explicit conflict resolution.
10. Encrypted local storage, device pairing, device revocation.
11. Automatic encrypted daily backup, 30-day retention, external-drive copy, verified restore, PC migration.
12. Update mechanism for Windows (automated) and Android (assisted).

## 1.3 Explicitly out of scope for MVP **[N]**

Multi-user accounts and roles; accounting/ledger; payroll; OCR/AI; email/IMAP ingestion; web client; iOS; cloud database; real-time collaborative editing; plugin/script execution; invoicing PDF generation; bank synchronisation; barcode/QR pairing.

## 1.4 Non-goals that v1 implied and that are now refused **[N]**

- IDEAL **does not** guarantee remote reachability from any network. It guarantees offline integrity plus a documented set of connectivity paths (§9).
- IDEAL **does not** silently install Android updates.
- IDEAL **does not** loaded arbitrary third-party code at runtime.

---

# PART 2 — ARCHITECTURE

## 2.1 Component overview **[N]**

```text
┌──────────────────────── Windows 11 PC ─────────────────────────┐
│  IDEAL.Server  (Windows service, LocalSystem-free account)     │
│    ├── Kestrel HTTPS endpoint  (LAN 8443, optional WAN)        │
│    ├── Local IPC endpoint      (named pipe, owner-only ACL)    │
│    ├── Domain services (documents, reminders, backup, update)   │
│    ├── Sync engine  (change log, conflict store, blob store)    │
│    ├── SQLCipher database   %ProgramData%\IDEAL\data\ideal.db   │
│    ├── Content-addressed blob store  data\blobs\aa\bb\<sha256>  │
│    └── Logs / audit  %ProgramData%\IDEAL\logs\                  │
│                                                                 │
│  IDEAL.Desktop (WPF, per-user, unprivileged)                    │
│    └── French UI — IPC client only, never touches the database  │
│                                                                 │
│  IDEAL.Tray (per-user, autostart)  → toasts, server supervision  │
│  IDEAL.Updater (short-lived, launched by the service)            │
└─────────────────────────────────────────────────────────────────┘
                    ▲ TLS 1.3, pinned server certificate,
                    │ device certificate (mTLS)
        ┌───────────┴────────────┐
        │  Android device A      │   … device B, C
        │  IDEAL app (Compose)   │
        │  SQLCipher DB + blobs  │
        │  Outbox + sync client  │
        │  AlarmManager timers   │
        └────────────────────────┘
```

## 2.2 Process model **[N]**

| Process | Lifetime | Privilege | Owns |
|---|---|---|---|
| `IDEAL.Server` | Windows service, auto-start, survives logoff | dedicated service account `NT SERVICE\IDEALServer` | database, blobs, sync authority, backup, update staging |
| `IDEAL.Desktop` | user session, launched by user | standard user | nothing durable |
| `IDEAL.Tray` | user session, autostart at logon | standard user | notifications, server start/stop requests |
| `IDEAL.Updater` | seconds, launched by service | service rights | file replacement |

## 2.3 Single-writer rule **[N] — correction of v1 §3.1**

**Exactly one process writes the database: `IDEAL.Server`.** The desktop application has no database driver reference at all (enforced by project reference rules and a CI check).

Rationale: SQLite in WAL mode tolerates readers but concurrent writers across processes produce `SQLITE_BUSY` storms, and a crash in one writer leaves the other operating on a file whose locks are unreliable. Two writers also create two interpretations of "current version number", which destroys the sync model.

Consequences (all intentional):
- The desktop is a thin client; it can be replaced or duplicated later without touching data.
- Every desktop operation is a request to the server, which validates it. Validation and audit live in one place.
- If the service is down, the desktop shows `Serveur arrêté` and offers to start it; it does not fall back to direct writes.

## 2.4 Desktop ↔ server channel **[N]**

- Transport: **named pipe** `\\.\pipe\ideal-server-v1`, ACL restricted to the installing user and `Administrators`.
- Framing: length-prefixed JSON (or MessagePack) request/response plus a server-push event stream for status/notification events.
- Authentication: per-install token (32 random bytes) minted at install, stored in `%ProgramData%\IDEAL\ipc.token` (ACL: service + installing user), read by both sides. Prevents any other local process from driving the API.
- Fallback for tooling: loopback HTTPS is **disabled by default**.

## 2.5 Trust boundaries **[N]**

| Boundary | Crossing | Control |
|---|---|---|
| LAN → server | Android device | mTLS with device certificate + device status check |
| WAN → server (if enabled) | Android device | same, plus explicit opt-in and firewall rule on Private+Public |
| Local process → server | desktop/tray | named pipe ACL + install token |
| Service → GitHub | update check | TLS + Ed25519 signature over release manifest |
| Backup file → outside | USB disk | AES-256-GCM + Argon2id-wrapped key |
| Admin on the PC | everything | **out of scope to defend** — documented honestly (§7.7) |

## 2.6 Module structure **[N]**

Modular monolith, one deployable, bounded contexts as separate assemblies:

```text
src/
  Ideal.Domain            entities, value objects, invariants, domain events
  Ideal.Data              SQLCipher context, migrations, repositories, FTS
  Ideal.Sync              change log, protocol, conflict engine, blob transfer
  Ideal.Security          key hierarchy, certificates, pairing, tokens
  Ideal.Backup            snapshots, retention, restore, verify
  Ideal.Update            release check, verification, staging, rollback
  Ideal.Server            host, endpoints, IPC, jobs
  Ideal.Desktop           WPF, MVVM, French resources
  Ideal.Tray              notifications, autostart
  Ideal.Updater           file swap
  Ideal.Contracts         DTOs + protocol version (shared server/desktop)
  tests/…                 unit, integration, sync-simulator, backup-golden
```

Cross-context calls go through interfaces in `Ideal.Domain`; no assembly may reference another context's `Data` layer. This is what makes "add a module without rewriting" true — see §14.

---

# PART 3 — TECHNOLOGY STACK (LOCKED)

Note: the licences marked "permissive" below impose attribution obligations listed in §3.4.

| Layer | Choice | Version | Why | Licence | Cost |
|---|---|---|---|---|---|
| Runtime | **.NET** | 10 (LTS, to Nov 2028) | Supported, single language for server/desktop, low memory, first-class Windows service | MIT | 0 |
| Server host | ASP.NET Core minimal API (Kestrel) + `Microsoft.Extensions.Hosting.WindowsServices` | 10 | Native Windows service lifecycle, recovery actions via SCM | MIT | 0 |
| Desktop UI | **WPF** (.NET 10) + `WPF-UI` control library, MVVM Toolkit | — | Mature, ~120–200 MB RSS, real native printing, no browser engine | MIT | 0 |
| ORM / DB access | EF Core 10 + `Microsoft.Data.Sqlite` + `SQLitePCLRaw.bundle_e_sqlcipher` | 10 | Migrations, LINQ, SQLCipher binding | MIT / BSD-3 | 0 |
| Database | **SQLite 3 (SQLCipher 4, AES-256)** | — | Embedded, single file, FTS5, proven on Windows and Android | public domain / BSD-3 | 0 |
| Android | **Kotlin + Jetpack Compose**, minSdk 26, targetSdk current | — | Official stack, best background/notification control, Compose polish | Apache-2.0 | 0 |
| Android DB | Room + `net.zetetic:sqlcipher-android` | — | Encrypted Room, 16 KB page safe | Apache-2.0 / BSD-3 | 0 |
| Android crypto | Android Keystore (EC P-256, non-exportable) | — | Device identity without exportable private keys | platform | 0 |
| Transport | TLS 1.3, self-signed ECDSA P-384 server cert, **mTLS** device certs | — | No CA cost, pinning at pairing, mutual auth | — | 0 |
| CRC | HTTP/2 REST + resumable blob endpoints | — | Simple, debuggable, versionable | — | 0 |
| Windows installer | **WiX Toolset v5** (MSI) | — | Per-machine install, service install/control, repair, uninstall | MS-RL / OSS | 0 |
| Update signing | **Ed25519** (libsodium via `NSec`/`Sodium.Core`) | — | Free alternative to paid Authenticode | ISC / MIT | 0 |
| Backup format | `.idealbackup` = Zip64 container + manifest + detached Ed25519 signature | — | Inspectable, streaming, verifiable | — | 0 |
| Backup crypto | AES-256-GCM streaming + Argon2id KDF | — | Standard, free | — | 0 |
| Logging | Serilog → rolling JSON files in `%ProgramData%` | — | No telemetry, local only | Apache-2.0 | 0 |
| Tests | xUnit, FsCheck (property-based), Playwright-free UI smoke via accessibility, Android instrumentation | — | — | Apache/MIT | 0 |
| CI | GitHub Actions (unlimited minutes on public repos) | — | Builds Windows + Android | — | 0 |

## 3.1 Rejected alternatives **[I]**

| Option | Rejected because |
|---|---|
| Electron / React desktop | 400–600 MB RSS destroys the 4 GB budget; no benefit over WPF here |
| WinUI 3 / Windows App SDK | Modern look, but MSIX packaging conflicts with a Windows *service*, adds ~60 MB and a second update channel |
| Flutter for Windows + Android | Attractive shared UI (~150 MB), but loses native printing fidelity, and would still need a second language for the server |
| .NET MAUI (Windows + Android) | Shares C# domain logic, but Windows head is WinUI with the same service/packaging friction, and its Compose/Android ecosystem is weaker for background alarms |
| Avalonia | Viable; weaker native printing; keep as fallback if cross-platform desktop becomes a requirement |
| Dart/Node/Python server | Weaker Windows service integration, no SCM recovery, worse installer story, more moving parts |
| CouchDB/PouchDB replication | Needs a CouchDB server (heavy for 4 GB), or a paid hosted sync service |
| PowerSync / ElectricSQL / Realm Sync | Commercial services — violates P-05 |
| PostgreSQL/MySQL on the PC | Server-class memory footprint, service overhead, no benefit at this scale |
| Docker/Kubernetes | Explicitly excluded by the owner, and pointless on one PC |

## 3.2 Android minimum version **[N]**

minSdk 26 (Android 8.0) — covers essentially all devices in service, gives Keystore + notification channels + foreground service APIs. targetSdk = current stable at each release (required for installability on new devices and for correct permission behaviour).

## 3.3 Memory budget on 4 GB **[N]**

| Component | Steady-state target | Hard ceiling |
|---|---|---|
| `IDEAL.Server` | ≤ 200 MB | 250 MB |
| `IDEAL.Desktop` | ≤ 180 MB | 260 MB |
| `IDEAL.Tray` | ≤ 40 MB | 55 MB |
| SQLite page cache (server) | 32 MB default | 64 MB |
| Combined IDEAL footprint | ≤ 420 MB | 550 MB |

**Budget revised after Phase 0 measurement.** The original 90 MB/150 MB service target was wrong: a Release ASP.NET Core service with SQLCipher and Serilog measured **168 MB idle / 189 MB after a sync round-trip** (workstation GC; server GC was 174/198 MB). This is a runtime floor, not a leak. On Windows 11 using 2.0–2.6 GB, a 420 MB combined footprint still leaves ~1.2 GB free, so the architecture is unaffected; only the number was optimistic. Windows RSS must be re-measured before the figure is final.

Measured with a 5,000-document / 20 GB library fixture. Exceeding a hard ceiling is a release blocker.

## 3.4 Third-party attribution obligations **[N]**

SQLCipher Community Edition requires its BSD-3 notice **in a user-accessible location**. Mandatory: an `À propos / Licences` screen in both applications listing SQLCipher, SQLite, .NET, WPF-UI, Serilog, libsodium and AndroidX licences. This is a legal requirement, not a nicety.

---

# PART 4 — DATA MODEL AND STORAGE

## 4.1 Conventions **[N]**

- Primary keys: **UUIDv7** stored as 16-byte BLOB (time-ordered, index-friendly, collision-free across devices).
- All timestamps stored as **UTC integer milliseconds**; display converted in `Europe/Paris` (configurable zone).
- Soft deletion only, via `deleted_at INTEGER NULL` on every syncable table.
- Every syncable table has: `id`, `rev INTEGER NOT NULL DEFAULT 1`, `seq INTEGER NOT NULL`, `updated_at`, `deleted_at`, `created_by_device`.
- No `ON DELETE CASCADE` on any table holding user content. Deleting a folder never deletes documents: children are re-parented to the trash root and flagged, in one transaction.
- Money as integer cents + ISO currency code; never floating point.
- Booleans as `INTEGER NOT NULL DEFAULT 0`.

## 4.2 Core tables **[N]**

```text
-- Identity & devices
company_profile(id, name, legal_form, siret, vat_number, address_json, phone, email, logo_blob, created_at)
owner_account(id, display_name, password_hash, password_salt, passphrase_wrapped_dek, recovery_wrapped_dek, recovery_confirmed_at, created_at)
device(id, name, platform, public_key_fingerprint, certificate_pem, status, paired_at, last_seen_at, last_sync_at, revoked_at, app_version)
pairing_code(id, code_hash, created_at, expires_at, used_at, attempts, issued_by)

-- Structure
folder(id, parent_id, name, icon, color, description, sort_order, archived_at, path_cache, depth)
category(id, name, icon, color, is_system, sort_order)
document_type(id, name, category_id, template_json)
custom_field_definition(id, scope, key, label_fr, field_type, options_json, required, sort_order, applies_to_category_id)
custom_field_value(id, definition_id, entity_type, entity_id, value_text, value_number, value_date, value_bool, value_ref)

-- Content
document(id, title, folder_id, category_id, document_type_id, reference, notes, status, archived_at, search_text)
document_version(id, document_id, version_number, file_name, mime_type, size_bytes, sha256, blob_id, created_at, note)
attachment(id, owner_type, owner_id, file_name, mime_type, size_bytes, sha256, blob_id, caption, sort_order, created_at)
blob(id, sha256, size_bytes, storage_path, ref_count, created_at)   -- content-addressed

-- Business modules
client(id, name, contact_name, email, phone, address_json, notes, category, active)
supplier(id, name, contact_name, email, phone, address_json, notes, active)
contract(id, title, reference, party_type, party_id, start_date, end_date, renewal_date, amount_cents, currency, auto_renew, notes)
invoice(id, reference, direction, party_id, issue_date, due_date, amount_cents, currency, status, paid_at, payment_note)
vehicle(id, label, registration, vin, insurance_expiry, inspection_due, notes)
vehicle_document(id, vehicle_id, attachment_id, document_kind)

-- Reminders
reminder(id, title, description, owner_type, owner_id, priority, status, snooze_until, completed_at, recurrence_rule, timezone, lead_days_json, notify_channels)
reminder_occurrence(id, reminder_id, due_at_utc, lead_days, state, notified_at, occurrence_key)  -- materialised
calendar_event(id, title, description, starts_at, ends_at, all_day, location, linked_type, linked_id, reminder_id)

-- Sync
change_log(seq INTEGER PRIMARY KEY AUTOINCREMENT, entity_type, entity_id, op, rev, device_id, payload_json, created_at)
sync_cursor(device_id PRIMARY KEY, last_seq, last_success_at)
applied_op(op_id PRIMARY KEY, device_id, applied_at, seq)
conflict(id, entity_type, entity_id, field, base_value_json, local_value_json, remote_value_json, device_a, device_b, created_at, resolved_at, resolution)
tombstone(id, entity_type, entity_id, deleted_at, gc_eligible)

-- Operations
backup_run(id, started_at, finished_at, kind, size_bytes, sha256, status, error, verified_at)
update_history(id, from_version, to_version, applied_at, status, notes)
audit_log(id, at, actor_type, actor_id, action, entity_type, entity_id, detail_json, ip_or_local)
app_setting(key PRIMARY KEY, value_json, updated_at)
schema_version(version PRIMARY KEY, applied_at, description)
```

## 4.3 Why categories and custom fields are rows **[N]**

Creating a folder, a category, a document type or a custom field must never alter the schema (v1 §18.4 already demands this). Storing them as **rows** — not as columns, and not as `ALTER TABLE` at runtime — is what makes that true. Custom values live in `custom_field_value` with typed columns, indexed by `(definition_id, value_text)` and `(definition_id, value_date)` so search stays responsive.

## 4.4 Search index **[N]**

- `FTS5` external-content table over `document(search_text, title, reference)` plus `custom_field_value.value_text`.
- Accent folding: an extra `search_fold` column built at write time (`é→e`, `ç→c`), because the default `unicode61` tokenizer does not fold accents and French users type without them.
- No French stemming in MVP; document the limitation.
- Optional (post-MVP): extract text from PDF (`PdfPig`), DOCX (Open XML SDK), XLSX/CSV into `search_text` in a background job, capped at 5 MB of text per document.
- Index is rebuilt by a migration-safe job if `schema_version` requires it; never rebuilt on ordinary startup.

## 4.5 Attachment and blob rules **[N]**

- Maximum size per file: **100 MB** (default, configurable 10–500 MB). Maximum per upload request: 200 MB total.
- Filenames are never used as paths. Storage path is derived only from the SHA-256: `blobs\<aa>\<bb>\<sha256>`.
- Format allow-list for MVP: PDF, JPG, PNG, WEBP, TXT, DOCX, XLSX, CSV. Anything else is stored as an opaque attachment but never previewed or executed.
- Validation: MIME sniffing on magic bytes (not the extension), size check, SHA-256 computed while streaming, duplicate detected by hash and linked instead of stored twice.
- Attachments are never executed, never rendered by a browser engine, and never served from the API without an authenticated, ownership-checked request.
- `ref_count` is maintained transactionally; a blob is deleted only when `ref_count = 0` **and** no tombstone references it **and** the trash retention window (30 days) has expired.

## 4.6 Deletion, trash and recovery **[N]**

1. Delete → `deleted_at` set, row moved to trash view, tombstone recorded for sync.
2. Trash holds items for **30 days** (configurable 7–90).
3. Restore clears `deleted_at` and re-emits a `restore` change.
4. Permanent delete is explicit, confirmed in French, and also purges blob references.
5. `gc_eligible` for a tombstone is set when every paired device's `sync_cursor.last_seq` exceeds the tombstone's `seq`. A device that has been offline longer than the tombstone retention (90 days default) must perform a **full resync** — the server tells it so.

## 4.7 Migrations **[N]**

- Versioned, forward-only, numbered `NNNN_description.sql`, applied inside a transaction, recorded in `schema_version`.
- Every migration runs **after** an automatic pre-migration backup; a failed migration restores that backup automatically and reports in French.
- Every migration must be tested against a fixture database from the previous release (N-1 → N), and is idempotent under re-run protection.
- Migrations are additive wherever possible (new table, new nullable column, new index). Destructive changes require a documented `expand → migrate → contract` sequence across two releases.
- A migration that exists in code but not in `schema_version` must run at service start, before the API opens a port.

---

# PART 5 — SYNCHRONIZATION PROTOCOL (NORMATIVE)

## 5.1 Authority and ordering **[N]**

The Windows server is the sole authority for ordering. Devices never decide final order. Device clocks are used for display and for conflict metadata only — never for ordering.

## 5.2 Endpoints **[N]**

| Method | Path | Purpose |
|---|---|---|
| `POST` | `/v1/sync/handshake` | protocol version, server version, min client version, server id |
| `GET` | `/v1/sync/changes?since=<seq>&limit=500` | pull ordered changes |
| `POST` | `/v1/sync/push` | push up to 200 operations |
| `POST` | `/v1/sync/ack` | acknowledge applied cursor |
| `POST` | `/v1/blobs/{sha256}` | upload blob (idempotent, `Content-Range` supported) |
| `GET` | `/v1/blobs/{sha256}` | download blob (range requests supported) |
| `GET` | `/v1/blobs/{sha256}/exists` | avoid re-upload |
| `POST` | `/v1/pair/begin`, `/v1/pair/claim`, `/v1/pair/confirm` | pairing (§6) |
| `GET` | `/v1/health` | liveness + version (unauthenticated, no data) |

All endpoints except `/v1/health` and `/v1/pair/*` require a valid device certificate and `status = active`.

## 5.3 Pull **[N]**

Response contains `changes[]` ordered by `seq` ascending, each with `{seq, entityType, entityId, op, rev, payload, deletedAt}` and a `nextSeq` plus `hasMore`. The device applies changes in order inside one transaction, then stores `last_seq = nextSeq`. Applying must be idempotent (a change already applied for that `rev` is skipped).

## 5.4 Push **[N]**

Each operation: `{opId, entityType, entityId, op, baseRev, payload, deviceId, clientTimeUtc}`. Server behaviour, inside a single transaction per batch:

1. If `opId` was already applied → return `status: duplicate`, no change.
2. Load current record. If it does not exist and `op = create` → insert with `rev = 1`, `seq = next()`, append `change_log`.
3. If `baseRev == current.rev` → apply, `rev = current.rev + 1`, `seq = next()`, append `change_log`.
4. If `baseRev != current.rev` → **do not apply**. Compute field-level diff between payload, `baseRev` snapshot and current. If field sets are disjoint → apply merged result with `rev+1`. Otherwise → insert `conflict` row and return `status: conflict` with the server record.
5. Delete with stale `baseRev` where the record was edited → conflict, not deletion.
6. The response returns `serverSeq` and `rev` per operation; the device updates its local record so the next push is consistent.

## 5.5 Conflict policy **[N]**

| Situation | Automatic action | User interaction |
|---|---|---|
| Different fields edited concurrently | Merge, no loss | None |
| Same field edited concurrently with different values | Both values stored; **remote value becomes current**, local value is kept in the conflict record | Conflict inbox entry `Conflits (1)` |
| Delete vs edit | Edit wins, delete recorded as conflict | Inbox entry |
| Create with same UUID (only possible from our own export/import) | Keep the older, mark duplicate | Inbox entry |
| Attachment replaced concurrently | Both blob versions kept, both listed as document versions | Inbox entry |

Resolution UI (French): `Conflits` → `Conserver la version de cet appareil` / `Conserver la version du serveur` / `Fusionner manuellement` (field by field). Resolution creates a new change with `rev+1`, so it propagates normally. **No conflict may be dismissed without a decision**, and nothing is deleted by resolution.

## 5.6 Blobs **[N]**

- Uploaded separately from records, after the record push succeeds (record references `sha256`).
- Idempotent by hash; resumable with `Content-Range`; server verifies the hash on completion and rejects a mismatch with `409`.
- Download on demand, cached locally, verified against `sha256` on arrival; a corrupt download is deleted and retried once.
- Per-document policy: `attachment_sync_policy` = `metadata_only` (default for devices with < 2 GB free) or `full`. The UI states clearly which documents are available offline (`Disponible hors ligne` badge).
- Transfer concurrency: 2 parallel connections, 64 KB–1 MB streams, never buffered fully in memory.

## 5.7 Offline outbox **[N]**

Durable table `outbox(op_id, entity_type, entity_id, op, base_rev, payload_json, created_at, attempts, last_error, next_attempt_at)`. Flushed FIFO with exponential backoff (5 s → 5 min, cap). Survives app kill and reboot. The local record is always updated **first** locally (optimistic), so the UI never blocks on the network. Failed operations stay visible in `Synchronisation — 3 opérations en attente`.

## 5.8 Version compatibility **[N]**

- Protocol version `major.minor`. Server exposes `minClientProtocol`. Client exposes `clientProtocol`.
- `major` mismatch → refuse sync with `MISE À JOUR REQUISE` plus minimum versions.
- Minor mismatch → operate in compatibility mode; server ignores unknown fields; client ignores unknown entity types (forward compatibility).
- An Android build older than `minClientProtocol` may still read its local data but cannot sync. It must say so explicitly, in French, with a link to the APK.

## 5.9 Full resync **[N]**

Triggered when: device cursor is older than tombstone retention, local DB is corrupt, or the owner requests it. Flow: `POST /v1/sync/reset` → server marks the device `resetting` → device drops cache (keeping unsynced outbox and attachments) → full pull in pages of 500 → normal operation. The outbox is flushed **after** the full pull so local edits are not lost.

---

# PART 6 — DEVICE PAIRING AND IDENTITY

## 6.1 Scope **[N]**

One owner account. Multiple Android devices. No QR code. Pairing happens on the same local network by default; it may also happen over a remote path if the owner has enabled one, but pairing over the internet requires an extra confirmation (§6.4).

## 6.2 Pairing flow (no QR) **[N]**

```text
Windows: Appareils connectés → Ajouter un appareil
  1. Service generates:  code (9 chars, Crockford base32, no 0/O/1/I/L/U)
                        expiry = now + 10 min, single use, 5 attempts total
  2. Screen shows:      code + server address candidates (LAN IPv4, IPv6, hostname)
Android:  Ajouter un serveur
  3. User types the address (or picks a discovered one) and the code
  4. TLS handshake: device receives server certificate, computes fingerprint
  5. POST /v1/pair/claim {code, deviceName, devicePubKey}
  6. Server: validates code (constant-time, attempts counter), creates pairing session,
     returns {serverId, serverName, sasNonce}
  7. Both screens display the same 6-digit SAS = f(serverPubKey, devicePubKey, sasNonce)
  8. User confirms the SAS matches *on both devices*
  9. POST /v1/pair/confirm {sessionId, deviceSignature, sasConfirmed:true}
 10. Server issues the device certificate (valid, tied to devicePubKey), marks device active
 11. Device stores: server cert (pinned), client cert + key (Keystore-backed), serverId
 12. First sync begins automatically
```

Why step 7 exists: the pairing code proves the user is in front of the Windows screen; the SAS proves the phone is talking to **that** PC and not to an impostor that also knows the code. Without it, pairing on a shared Wi-Fi is a man-in-the-middle invitation.

## 6.3 Pairing constraints **[N]**

- Code TTL 10 minutes; single use; attempt counter persisted; server-wide rate limit of 5 attempts per 10 minutes.
- Pairing endpoint is disabled unless the owner has the pairing screen open (a pairing window), which reduces the attack surface to near zero.
- The code is **never** used as a key, never stored in plaintext (only `code_hash`), never logged.
- A maximum of 10 paired devices.
- Each pairing is recorded in `audit_log` with device name, platform, and IP.

## 6.4 Remote pairing **[N]**

Allowed only when remote access is enabled and healthy, and only with an additional confirmation: the Windows screen displays the SAS and the phone's name, and the owner must click `Autoriser cet appareil` after reading the phone's SAS. Remote pairing is refused entirely if the path is a public relay the owner has not explicitly trusted.

## 6.5 Device lifecycle **[N]**

| State | Meaning | Behaviour |
|---|---|---|
| `pending` | code issued, not confirmed | no data access, expires in 10 min |
| `active` | paired and authorised | full sync |
| `suspended` | owner paused the device | 403 + French message; local data stays readable, no sync |
| `revoked` | certificate invalidated | 401 on every request; re-pairing requires a new code |

- Revocation is immediate server-side: certificate fingerprint is added to a deny-list checked on every request, and open connections for that device are closed.
- Renaming a device is a normal syncable change.
- `last_seen_at` is updated on every authenticated request, `last_sync_at` on every successful sync — both shown in the device list.

## 6.6 Device identity on Android **[N]**

- EC P-256 key pair generated in Android Keystore, `setUserAuthenticationRequired(false)` but `StrongBox`/TEE when available, non-exportable, non-migratable.
- The device certificate is signed by the server's intermediate CA (generated at install, stored with the data folder, included in backups).
- The device never stores a reusable password; losing the phone means revoking the device, not changing a shared secret.

---

# PART 7 — SECURITY REQUIREMENTS

## 7.1 Transport **[N]**

- TLS 1.3 only (TLS 1.2 permitted as fallback for old Android, never below), AEAD cipher suites only.
- Server certificate: self-signed ECDSA P-384, generated at install, CN = `IDEAL-<serverId>`, 10-year validity, stored with the data folder and **included in backups** so that a restore does not force re-pairing.
- Pinning: the device stores the server certificate fingerprint at pairing and rejects any other certificate on subsequent connections (no CA trust involved, no cost).
- Device authentication: mutual TLS with the device certificate. Application-level `deviceId` in the header must match the certificate's subject; the server rejects mismatches.
- No plaintext HTTP listener ever. No "insecure mode" toggle.
- Bind addresses: `127.0.0.1` + LAN interface by default; public interface only after explicit activation in `Accès à distance`, which creates a Windows Firewall rule scoped to the selected profile.

## 7.2 Key hierarchy **[N]**

```text
owner passphrase ──Argon2id(m=64MiB, t=3, p=4, salt=16B)──► KEK ──AES-256-GCM wrap──► DEK
Windows DPAPI (service account, machine scope) ───────────────────AES-256-GCM wrap──► DEK
recovery code (128-bit, 24 words) ──Argon2id──► KEK2 ──AES-256-GCM wrap──► DEK
DEK ──► AES-256-GCM (per blob, per snapshot, per manifest) with a random 96-bit nonce
```

Rules:

- The DEK is random, generated once, never derived from a password.
- Both wraps (DPAPI and passphrase) and the recovery wrap are stored in the header of every backup.
- Changing the passphrase re-wraps the DEK; it never re-encrypts the library.
- The recovery code is displayed once, must be transcribed and re-entered to enable automatic backups.
- If all three wraps are lost, the data is unrecoverable. This is stated in French in the onboarding and is the price of real encryption.

## 7.3 Data at rest **[N]**

- Database: SQLCipher, AES-256, `PRAGMA cipher_memory_security = ON`, key never in a command line, never in a log, passed via `PRAGMA key` on an exclusive connection.
- Blobs: each file individually AES-256-GCM encrypted (".iblob" container: 16-byte nonce + ciphertext + 16-byte tag). The content-addressed filename uses the SHA-256 of the **plaintext**, computed while streaming.
- Key material in memory: `SecureString`/`CryptographicOperations.ZeroMemory` on disposal; no key in `appsettings.json`.
- Android: same model; the SQLCipher passphrase is a random 32-byte value wrapped by an Android Keystore AES key (`setUserAuthenticationRequired(false)`, Keystore-backed), so it is never stored in plaintext prefs.
- Logs, temp files, crash dumps, and the print spooler: no plaintext document content by design (previews render from decrypted buffers in memory, and temp files, when unavoidable, are deleted in a `finally`).

## 7.4 Least privilege on Windows **[N]**

- Service account: `NT SERVICE\IDEALServer` (virtual account created by SCM), not `LocalSystem`, not the user.
- ACLs: `%ProgramData%\IDEAL` full control for the service account and `Administrators`; read-only for `Users` on the logs folder only if diagnostics export is needed.
- The desktop app runs as a standard user and never requires elevation — only the installer does.
- Firewall rule created by the installer: inbound TCP 8443, Private profile by default, Public profile only on explicit opt-in.

## 7.5 Revocation and lost devices **[N]**

After revocation: certificate deny-list + `status = revoked` + closed sessions. The device keeps local data (that is unavoidable) but can never sync again. Required French text in the app and docs: remote revocation cannot erase data already on an offline device; for a lost phone, also use the phone's own remote-wipe/lock.

## 7.6 Audit log **[N]**

Records: document create/update/delete/restore, attachment add/replace, folder move, device pair/rename/revoke, backup create/verify/restore, update apply/failure, migration, conflict resolution, login/owner passphrase change.

Never records: passwords, key material, tokens, attachment content, document text. Retention 180 days default (configurable), exportable as CSV for the owner.

## 7.7 Honest limits **[N]**

The documentation and the `Sécurité` settings screen must state: a local administrator, or malware running as the service account, can read the data while IDEAL runs. At-rest encryption protects against stolen hardware and stolen backups, not against a live privileged attacker. Recommending BitLocker and a Windows account password is part of the onboarding.

---

# PART 8 — BACKUP AND DISASTER RECOVERY

## 8.1 Policy **[N]**

- Automatic encrypted backup **once per day**, at a configurable local time (default 02:00), plus a catch-up run at service start if the day's backup is missing (laptop powered off at night).
- Retention: **30 daily snapshots** (P-08), plus optional weekly/monthly consolidation (decision D-05).
- Every backup is verified: archive digest, Ed25519 signature, and a manifest record count.
- Once a week, an automatic **restore-verify** into a temp folder (counts + sampled blob hashes), result shown as `Dernière vérification : OK`.
- A pre-update backup and a pre-migration backup are always taken, independent of the daily schedule.

## 8.2 Backup content and incremental model **[N]**

`.idealbackup` (Zip64):

```text
database.sqlcipher          consistent snapshot (VACUUM INTO)
manifest.json               versions, schema, counts, blob list, serverId, machine, createdAt
blobs/<aa>/<bb>/<sha256>    only blobs new since the previous snapshot in the chain
wrapped-dek-dpapi.bin | wrapped-dek-passphrase.bin | wrapped-dek-recovery.bin
server-identity.pfx         TLS identity + intermediate CA (enables no-repair restore)
signature.ed25519           over the archive digest
```

Deduplication is by SHA-256: an unchanged 50 MB PDF is stored once across all 30 snapshots. Storage therefore grows with *changes*, not with *days*.

## 8.3 What is never done **[N]**

- Never format, repartition, or delete unrelated files on an external drive.
- Never write outside `IDEAL-Backups\` on a removable volume.
- Never delete the oldest backup before the new one is written and verified.
- Never run a backup with less than 5 % free space remaining on the target.
- Never store a backup unencrypted, even temporarily.

## 8.4 External drive **[N]**

Detection of removable volumes; if a volume contains `.ideal-target` or a previously chosen `IDEAL-Backups` folder, it is an eligible target. The UI shows `Sauvegarde externe : E:\IDEAL-Backups (dernière : hier 02:00)`. Copying to the external drive is a second, optional, clearly-labelled job — it is not a silent mirror.

## 8.5 Replacement PC **[N]**

Required capabilities:

1. Install IDEAL on the new PC.
2. `Restaurer une sauvegarde` → select `.idealbackup` → verify signature and digest → passphrase **or** recovery code → preview manifest → restore.
3. Restore DB, blobs, settings, reminder occurrences, audit log, device records and server identity.
4. If the server identity is restored, paired Android devices resume syncing with no action. If the owner regenerates the identity, all devices must re-pair — the UI must offer both and explain.
5. Verify: document count, attachment count, one attachment open, one reminder present, sync from one phone.

## 8.6 Restoration safety **[N]**

always: verify → stage to temp → swap → keep `data.before-restore-<timestamp>` → restart service → health check → offer to delete the safety copy after 7 days. A failed restore leaves the original data untouched.

---

# PART 9 — CONNECTIVITY MODES

## 9.1 What IDEAL promises **[N]**

1. **Offline always works.** Every device is fully usable with no network (P-06).
2. **Local network sync always works** when both devices are on the same LAN.
3. **Remote sync works when a path exists**, using a path the owner explicitly configured.
4. **No data is ever stranded**: a manual encrypted bundle export/import is always available.
5. IDEAL **never** claims remote reachability it has not verified. The UI shows the verified state.

## 9.2 Modes **[N]**

| Mode | Detection | Transport | MVP |
|---|---|---|---|
| A — LAN | same subnet / discovery / manual IP | direct HTTPS to LAN IP | **Yes** (baseline) |
| B1 — IPv6 direct | server has a global IPv6, firewall allows 8443 | direct HTTPS over IPv6 | **Yes** (recommended remote path) |
| B2 — Port forward + DDNS | owner configures router | direct HTTPS to hostname | Yes (wizard-guided) |
| B3 — Owner-managed VPN | owner runs Tailscale/ZeroTier/WireGuard | direct HTTPS to VPN address | Yes (documented, not bundled) |
| B4 — Public relay service | not built | — | **No** — would require a paid or non-commercial service |
| C — Offline | no route | local outbox | **Yes** |
| D — Manual bundle | USB / email / any file transfer | signed `.idealsync` file | Post-MVP (fallback design reserved) |

MVP implements A and B1 fully, B2 and B3 as documented, guided configurations. B4 is refused — there is no free, commercially licensed relay.

## 9.3 Discovery **[N]**

- UDP broadcast on the LAN (`239.255.77.77:47823`) announcing `{serverId, name, port, protocol}` every 30 s and on request; mDNS as a secondary mechanism.
- Discovery is informational only: the paired device still authenticates with mTLS.
- Manual address entry is always available, with an explicit IPv4/IPv6/hostname field and port, because many routers block multicast.
- `<hostname>.local`, `localhost` and loopback are rejected for pairing from a remote network.

## 9.4 Remote access wizard (French) **[N]**

`Paramètres → Accès à distance` shows a checklist with live results:

```text
[x] Le serveur écoute sur le réseau local                (192.168.1.24:8443)
[ ] Adresse IPv6 publique détectée                         (aucune)
[!] Redirection de port 8443                                (non configurée)
[ ] Test depuis l'extérieur                                 (non testé)
[i] Accès à distance : non configuré — la synchronisation
    fonctionne sur le réseau local.
```

Each line has a French explanation of what to do and a `Tester` button. The wizard must **never** enable a public listener without the owner clicking `Activer l'accès à distance`, and it must show a warning about exposing a service to the internet.

## 9.5 Security rules for remote mode **[N]**

- Public listener requires mTLS; there is no anonymous data endpoint.
- Pairing is disabled on the public interface unless the owner explicitly opens a pairing window.
- Failed authentication is rate-limited globally (per IP and per device fingerprint) with exponential lockout.
- Optional IP allow-list for known networks.
- The UI reports the last failed authentication attempt (`3 tentatives refusées hier à 22:14`).

---

# PART 10 — WINDOWS APPLICATION REQUIREMENTS

## 10.1 Installation **[N]**

- Per-machine MSI (WiX), installed to `C:\Program Files\IDEAL\app\<version>\` with a `current` junction.
- Creates the Windows service (`Automatic (Delayed Start)`, recovery: restart 60 s / 120 s / 300 s, reset after 1 day).
- Creates `%ProgramData%\IDEAL\` with ACLs for `NT SERVICE\IDEALServer`.
- Adds a firewall rule (Private profile) for TCP 8443, only when the owner enables LAN access (default: enabled for Private only).
- Adds the tray application to the current user's `Run` key at first launch.
- Uninstall removes program files and the service, **never** `%ProgramData%\IDEAL`, and offers to keep it explicitly.
- `Réparer` re-registers the service and firewall rule without touching data.

## 10.2 Server status panel **[N]** (French labels, exact strings)

`Serveur actif` / `Serveur arrêté` · `Démarré le …` · `Appareils connectés (2)` · `Dernière synchronisation : il y a 3 min` · `Synchronisation en attente : 0 opération` · `Espace utilisé : 4,2 Go (disque : 38 Go libres)` · `État de la base de données : saine` · `Dernière sauvegarde : hier à 02:00 — vérifiée` · `Accès à distance : non configuré` · `Version 1.0.0 (à jour)` · `Journal` (last 50 events, exportable).

Every value must be real (measured), never a placeholder — §19.3 of v1 is right about this.

## 10.3 Notifications **[N]**

The tray process owns Windows notifications. The service raises events over IPC: `reminder_due`, `sync_failed`, `backup_failed`, `backup_ok`, `update_available`, `service_error`, `device_paired`, `conflict_detected`, `storage_low`. Notifications respect quiet hours, per-category toggles, and never repeat the same reminder more than once per occurrence.

## 10.4 Printing and export **[N]**

- Print documents and attachments through the Windows print dialog (PDF and images natively; DOCX/XLSX via the associated application with an explicit warning).
- Print lists (document index, reminders, invoices) as a styled report with company header.
- Export: CSV (lists), copy of original attachments, and full-folder export with structure.

## 10.5 Settings **[N]**

Company profile, language (French only, but the setting exists and is locked), theme (light/dark/system), reduced motion, notification categories, reminder defaults, attachment size limit, backup schedule/targets/retention, remote access, devices, security (passphrase, recovery code), updates, diagnostics export, licences, about.

---

# PART 11 — ANDROID APPLICATION REQUIREMENTS

## 11.1 Baseline **[N]**

- Kotlin, Jetpack Compose, minSdk 26, targetSdk current, single-activity, Material 3 adapted to the IDEAL design system.
- Room + `sqlcipher-android`; the DB passphrase is a random 32-byte value wrapped by an Android Keystore key.
- App lock: optional biometric/PIN gate on launch (default off, recommended on).

## 11.2 Permissions **[N]**

| Permission | Purpose | Behaviour if denied |
|---|---|---|
| `INTERNET`, `ACCESS_NETWORK_STATE` | sync | app fully usable offline |
| `POST_NOTIFICATIONS` (13+) | reminders | app explains in French, deep-links to settings, still shows in-app list |
| `SCHEDULE_EXACT_ALARM` / `USE_EXACT_ALARM` | precise reminders | fall back to inexact scheduling with a visible notice `Rappels approximatifs` |
| `CAMERA` | document capture | import from gallery still works |
| `READ_MEDIA_IMAGES` (13+) / legacy read | picking files | — |
| `REQUEST_INSTALL_PACKAGES` | APK updates | manual update instructions |
| `FOREGROUND_SERVICE` + `dataSync` type | active sync only | sync runs in WorkManager only |
| `RECEIVE_BOOT_COMPLETED` | reschedule alarms | reminders resume on next app open |

No location, contacts, SMS, call-log or advertising permissions. No analytics SDK.

## 11.3 Background policy **[N]**

- `WorkManager` periodic sync: minimum 15 minutes, best effort, plus a one-time immediate worker after every local change and on connectivity regained.
- Foreground service only during a sync the user can see; respects the Android 15 six-hour cap by design (syncs are minutes, not hours).
- Never assume background execution is guaranteed: the app must be correct if it only ever syncs when opened.
- Reminders do not depend on sync at all — alarms are scheduled from materialised occurrences.

## 11.4 Features **[N]**

Dashboard (today's reminders, overdue), document browse by folder/category, search, document detail with metadata and attachments, create/edit document, camera capture with basic crop and multi-page capture to PDF (optional, post-MVP), attach files, preview PDF (AndroidX PDF/`PdfRenderer`), images, plain text, share/export, print, reminders list with snooze/complete, calendar, sync status, conflicts, device list (this device), settings, update check.

## 11.5 Update flow **[N]**

Check → show `Nouvelle version 1.2.0 — notes` → download to app cache → verify the signer matches the installed app → `PackageInstaller` session → system confirmation screen → user installs. On failure, show the French reason and a manual download link. Never attempt silent installation.

---

# PART 12 — FUNCTIONAL REQUIREMENTS BY MODULE

## 12.1 Dashboard **[N]**

Ordered blocks: `À traiter maintenant` (overdue + today), `Prochains 30 jours`, `Synchronisation`, `Sauvegarde`, `Documents récents`, `Ajouts récents`. Each item links to its record. Empty states are informative, not decorative.

## 12.2 Folders **[N]**

Create, rename, move (drag-and-drop and dialog), colour, icon, description, archive, restore, delete to trash. **Depth capped at 32 levels** (validated on create and move, French error `Profondeur maximale atteinte`). No cycles (move validation walks ancestors). `path_cache` maintained on rename for fast breadcrumbs.

## 12.3 Categories and document types **[N]**

User-defined, with icon and colour; seeded defaults (`Contrats`, `Factures`, `Assurances`, `Documents fiscaux`, `Administratifs`, `Contrôle technique`, `Maintenance`, `Garanties`, `Correspondance`). A category can be restricted to certain document types. Deleting a category re-assigns documents to `Non classé` — never deletes them.

## 12.4 Custom fields **[N]**

Types: text, long text, number, date, money, boolean, choice (single), reference (to client/vehicle). Scoped to document/contract/invoice/vehicle/client. Optional per category. Searchable when the type is text/number/date/choice. A field used by data cannot be deleted without a French confirmation explaining that values are archived, not lost.

## 12.5 Documents **[N]**

Create, edit metadata, attach files, versions, notes, link to contract/invoice/vehicle/client, attach reminders, archive, trash, restore, duplicate, export, print, view history. Deleting a record and deleting a file are distinct operations, both available, both explained.

## 12.6 Contracts **[N]**

Title, reference, party (client/supplier), start, end, renewal date, auto-renew flag, amount, currency, notes, attachments, reminders, status. Renewal date drives a default reminder set (30/15/7/1 days) that the user can edit.

## 12.7 Invoices (tracking) **[N]**

Reference, direction (issued/received), party, issue date, due date, amount, currency, status (`À payer`, `Payée`, `En retard`, `Annulée`), paid date, payment note, attachments, reminders. Never presented as accounting; the field labels say `Suivi des factures`.

## 12.8 Vehicles **[N]**

Label, registration, VIN (optional), insurance expiry, technical inspection due date, maintenance interval, mileage (optional), attached documents, notes, reminders. Expiry dates generate reminders automatically.

## 12.9 Reminders and occurrences **[N]**

- A `reminder` holds the rule; `reminder_occurrence` holds concrete `due_at_utc` instants materialised for the next 24 months and re-materialised when the rule changes.
- Lead times: any set of days before/after, e.g. 30/15/7/3/1/0/+3, editable per reminder; defaults configurable globally.
- Recurrence: RFC 5545 subset (daily, weekly, monthly by day-of-month, yearly) with an explicit IANA timezone (`Europe/Paris` default). Materialisation expands the rule in the record's timezone so DST does not shift reminders by an hour.
- Actions: complete, snooze (15 min, 1 h, tomorrow, custom), reschedule, disable, delete.
- History: every occurrence keeps `state` and `notified_at` so the user can see what happened.

## 12.10 Calendar **[N]**

Month/week/day views; events and reminder occurrences rendered together; click to open the record; keyboard navigation; `Aujourd'hui` button; reminder occurrences are read-only in the calendar (edit through the reminder).

## 12.11 Search **[N]**

Global search bar with: title, filename, reference, folder, category, party, date range, expiry range, custom field filters, archive toggle. Results < 200 ms over 5,000 documents. Saved searches (post-MVP).

## 12.12 Archive and trash **[N]**

Archive hides from default lists without deleting anything. Trash holds 30 days with restore and permanent delete. Both are visible to the owner with counts.

## 12.13 Settings and diagnostics **[N]**

Exports a `.zip` diagnostics bundle: logs (last 7 days), versions, DB integrity result, device list (fingerprints redacted), settings (secrets removed). Never includes documents or keys.

---

# PART 13 — UPDATES

## 13.1 Channel and manifest **[N]**

GitHub Releases. A single `manifest.json` asset per release:

```json
{
  "version": "1.2.0",
  "minSupportedVersion": "1.1.0",
  "minClientProtocol": "1.2",
  "schemaVersion": 17,
  "windows": {"url": "...", "sha256": "...", "size": 48213120, "minOs": "10.0.19045"},
  "android": {"url": "...", "sha256": "...", "versionCode": 1020000, "minSdk": 26},
  "notesFr": ["Correction de l'affichage du calendrier", "Amélioration de la synchronisation"],
  "releasedAt": "2026-12-05T10:00:00Z"
}
```

The manifest is signed with Ed25519; `manifest.json.sig` is published alongside it. The public key is compiled into both applications. No other update source is supported.

## 13.2 Windows update **[N]**

Behaviours: check once per day (`ETag`/`If-None-Match`, so the unauthenticated 60 requests/hour quota is never a concern), download in background, verify signature and hashes, **always** create a pre-update backup, stage, stop service, install via MSI into a new version folder, repoint `current`, run `--migrate`, start service, health check for 60 s, roll back on failure (previous version folder + pre-update backup).

Rules: never delete the previous two versions; never touch `%ProgramData%\IDEAL\data`; never migrate without a backup; never downgrade (schema is forward-only).

## 13.3 Android update **[N]**

Check → download → verify signer identity matches the installed application (a different signer means the user must uninstall, and the UI must say so in French) → `PackageInstaller` session → system confirmation. Never silent. Downgrade only via full uninstall with an explicit data-loss warning.

## 13.4 Changelog UI **[N]**

`Mises à jour`: current version, available version, `Nouveautés` (from `notesFr`), download progress, installation state, `Vérifier maintenant`, and the last 5 entries from `update_history`.

---

# PART 14 — EXTENSIBILITY MODEL

## 14.1 Guarantees **[N]**

| Guarantee | Mechanism |
|---|---|
| New folders/categories/document types/custom fields require no code and no migration | rows in extension tables (§4.3) |
| Adding a module never changes existing tables destructively | expand → migrate → contract; additive migrations only |
| A new client version can talk to an older server | protocol minor versioning, unknown fields ignored (§5.8) |
| An old client is never silently broken | `minClientProtocol` refusal with a French message |
| User data survives every update | data outside program folder, pre-update backup, forward-only schema |
| Stable identity across devices and backups | UUIDv7 primary keys, never renumbered |

## 14.2 Module contract **[N]**

Each module is an assembly implementing:

```csharp
interface IIdealModule {
    string Key { get; }                 // "contracts"
    int SchemaVersion { get; }          // its own migration set
    void RegisterServices(IServiceCollection services);
    void MapEndpoints(IEndpointRouteBuilder app);   // under /v1/modules/<key>
    IReadOnlyList<EntityDescriptor> Entities { get; }  // for sync + search registration
}
```

Modules are discovered at compile time and activated by a capability flag in `app_setting`. Enabling a module for a future feature therefore needs a release, but **never** a rewrite, a data migration of existing records, or a reinstall.

## 14.3 Refused extension mechanisms **[N]**

Runtime loading of third-party DLLs, script engines (Lua/JS), unsigned plugins, arbitrary SQL from the UI, and community extensions are **not supported**. Reason: the service holds the company's entire document library; executing third-party code inside it trades a small convenience for total compromise.

---

# PART 15 — USER EXPERIENCE AND DESIGN REQUIREMENTS

## 15.1 Language **[N]**

All user-facing text in French, resource-based, no literals in UI code (CI check). Dates `dd/MM/yyyy`, numbers with space thousands separator and comma decimal, currency `1 234,56 €`, week starts Monday. Error messages pair a French message with a stable diagnostic code.

## 15.2 Design system **[N]**

- Palette: deep navy/near-black surfaces for dark theme, warm off-white for light, one accent (a refined blue) and semantic colours (warning amber, danger red, success green). Contrast ≥ 4.5:1 for text, ≥ 3:1 for icons and borders.
- Typography: one humanist sans (Inter or Source Sans 3), self-hosted; scale 12/14/16/20/24/32; no more than three weights.
- Spacing on a 4 px grid; 8 px default rhythm; cards with 1 px borders and very subtle elevation rather than heavy shadows.
- Motion: 150–200 ms, transform/opacity only, one easing curve; the `Réduire les animations` setting (default: follow Windows) removes all non-essential motion.
- Iconography: one outline icon set (Lucide-style), 20/24 px, stroke 1.5.

## 15.3 Mandatory interaction states **[N]**

Every screen and every action defines: empty, loading (skeleton), success (non-blocking), error (French cause + retry), and destructive confirmation naming the object. No decorative or disabled-without-explanation controls. Any button that exists must work or not exist.

## 15.4 Accessibility **[N]**

Keyboard reachable everywhere, visible focus, screen-reader names on icon buttons, no colour-only status, minimum 44×44 dp touch targets on Android, text scaling up to 200 % without clipping on Android, 125–150 % on Windows.

## 15.5 Performance as UX **[N]**

Skeletons instead of spinners, optimistic UI with a clear sync badge, virtualised lists, debounced search (250 ms), pagination of 100 rows, thumbnails generated asynchronously and cached on disk (never in memory), PDF pages rendered on demand.

---

# PART 16 — NON-FUNCTIONAL REQUIREMENTS

## 16.1 Performance budgets **[N]**

| Metric | Target | Ceiling |
|---|---|---|
| Service RSS (steady) | ≤ 200 MB (measured 168 MB) | 250 MB |
| Desktop RSS (5,000 docs) | ≤ 180 MB | 260 MB |
| Tray RSS | ≤ 30 MB | 45 MB |
| Cold start (desktop to usable) | ≤ 3 s | 4 s |
| Document list scroll (5,000 rows) | 60 fps | 45 fps |
| Search over 5,000 docs | ≤ 100 ms | 200 ms |
| Open a 20 MB PDF | ≤ 1.5 s | 3 s |
| Attachment upload 20 MB (LAN) | ≤ 5 s | 15 s |
| Incremental sync of 1,000 changes | ≤ 2 s | 5 s |
| Daily backup of a 10 GB library (incremental) | ≤ 3 min | 10 min |
| Installer size | ≤ 60 MB | 90 MB |

## 16.2 Reliability **[N]**

- No data loss on process kill at any point (WAL + transactions + atomic file writes via temp-then-rename).
- Service auto-recovery via SCM plus tray supervision.
- Every background job is idempotent and resumable.
- Partial writes are detectable (checksums, staging files with `.partial` suffix).

## 16.3 Limits **[N]**

| Limit | Default |
|---|---|
| Max attachment | 100 MB (configurable 10–500) |
| Max total per document | 2 GB |
| Max folder depth | 32 |
| Max devices | 10 |
| Max custom fields per scope | 100 |
| Audit log retention | 180 days |
| Trash retention | 30 days |
| Sync batch | 200 ops / 500 changes |

## 16.4 Observability (local only) **[N]**

Structured logs with correlation IDs, rotation at 20 MB × 10 files per component, a health endpoint, and the diagnostics bundle. **No telemetry, no analytics, no phone-home.** The only outbound request the product makes is the update check, and it is disclosed in settings with an on/off switch.

## 16.5 Documentation set in the repository **[N]**

`PROJECT_STATUS.md`, `DEVELOPMENT_LOG.md`, `ARCHITECTURE.md`, `DATABASE_SCHEMA.md`, `SECURITY.md`, `TESTING.md`, `ROADMAP.md`, `CHANGELOG.md`. Every session appends to `DEVELOPMENT_LOG.md` (what, files, tests, known bugs, next action).

---

# PART 17 — MVP ACCEPTANCE CRITERIA

Each item must be demonstrated on real hardware. "Implemented" without a demonstration is not accepted.

## 17.1 Platform and runtime

1. MSI installs on a clean Windows 11 machine; the service starts automatically after reboot without any user action.
2. Closing the desktop window leaves the service running; a new desktop instance reconnects.
3. Killing `IDEAL.Server.exe` results in an automatic restart within 5 minutes (SCM recovery), with no data loss.
4. Uninstall/reinstall preserves all data.
5. Combined IDEAL RSS < 400 MB with a 5,000-document library on a 4 GB Windows 11 VM.

## 17.2 Data and documents

6. Create folders 32 deep, rename, move, archive, and restore; document identity preserved.
7. Create categories, document types and custom fields at runtime with no migration and no restart.
8. Attach PDF/JPG/PNG/DOCX/XLSX/CSV; preview the supported ones; print a PDF and export a CSV.
9. Delete a document, restore it from the trash, then purge it; blob is deleted only after refcount and retention expire.
10. Search across title, filename, reference, category, custom field and date range in < 200 ms over 5,000 documents (accents ignored on input).
11. Contracts, invoices and vehicles trigger reminders from their dates.

## 17.3 Sync

12. Two Android devices plus Windows edit the same record offline; all three converge; no edit is lost; a conflict appears in `Conflits` and is resolvable.
13. A network drop during a 100 MB upload resumes and completes with a matching SHA-256.
14. Duplicate replies (retry of an already-applied op) produce no duplicate records.
15. A revoked device is refused within one request; its local data stays readable.
16. A device offline longer than tombstone retention performs a full resync and loses nothing.

## 17.4 Reminders

17. A reminder fires on the phone with the PC powered off.
18. A reminder fires on Windows with the phone offline (tray notification).
19. Reboot the phone: alarms are rescheduled, no duplicates.
20. DST transition (last Sunday of March/October) does not shift a 09:00 reminder.
21. Exact-alarm permission denied → app still schedules with a visible `Rappels approximatifs` notice.

## 17.5 Backup and recovery

22. A daily encrypted backup is produced automatically, including a day when the PC was off at 02:00 (catch-up run).
23. 30 daily snapshots are retained; storage growth matches the incremental model (not 30× the library).
24. External drive backup works and never modifies unrelated files.
25. A corrupted backup is detected and refused before any write.
26. Full restore on a clean Windows 11 VM reproduces document counts, attachment hashes and reminders.
27. After a restore with persisted server identity, paired Android devices sync again without re-pairing.
28. Restore without the passphrase but with the recovery code succeeds.
29. A failed restore leaves the previous data intact.

## 17.6 Updates and security

30. N → N+1 update preserves data, runs migrations, and passes the health check.
31. A tampered installer is rejected before installation.
32. A failed migration triggers automatic rollback to the previous version.
33. Android update flow downloads, verifies the signer and hands over to the system installer; silent install is never attempted.
34. Invalid, expired and reused pairing codes are refused; brute force is rate-limited.
35. A certificate mismatch (pin violation) is refused with a French error.
36. Path traversal attempts in filenames cannot escape the blob directory.
37. All user-facing strings are French; the `Licences` screen lists SQLCipher and other attributions.

---

# PART 18 — OPEN ITEMS REQUIRING OWNER APPROVAL

Implementation of the affected phase is blocked until each is answered. Recommended values are those used in this document.

| ID | Question | Recommended | Blocks |
|---|---|---|---|
| D-01 | Remote access model: LAN only / LAN + IPv6 + port-forward wizard / + owner-managed VPN | LAN + wizard (B1, B2), VPN documented | Phase 1, 9.4 |
| D-02 | Accept single-writer desktop (no direct DB) | Accept | Phase 1 |
| D-03 | Backup retention shape | 30 daily (P-08), incremental | Phase 6 |
| D-04 | Mandatory passphrase + recovery code | Accept | Phase 1 |
| D-05 | Restore server identity to avoid re-pairing | Restore, with regeneration option | Phase 6 |
| D-06 | Windows code signing (Ed25519 free vs paid certificate) | Ed25519 for v1 | Phase 0 |
| D-07 | Android distribution (sideload vs Play later) | Sideload only | Phase 5 |
| D-08 | Target library size and max file size | ≤ 20 GB, ≤ 100 MB/file | Phase 6 |
| D-09 | Android minSdk | 26 | Phase 5 |
| D-10 | Approve the stack (§3) | Approve | Phase 0 |
| D-11 | MVP cut to reach ~4.5 months | Defer invoices/vehicles automation and auto-update | Planning |
| D-12 | Authorize the 2-week Phase 0 spike | Authorize | Phase 0 |
| D-13 | Repository visibility (public vs private) | Owner's call; see §6.5 of the audit | CI setup |

---

# PART 19 — IMPLEMENTATION RULES FOR THE BUILDING AGENT

1. No phase begins before the previous phase's exit criteria are demonstrated on real hardware.
2. The repository is public: never commit secrets, keystores, signing keys, tokens, or real customer data.
3. Feature branches, one logical change per commit; never force-push; never rewrite another branch.
4. Migrations are tested on an N-1 fixture database before being merged.
5. A feature is "done" only when: it builds, relevant automated tests pass, its failure paths are exercised, French strings exist, and `DEVELOPMENT_LOG.md` is updated.
6. Never report a build or test as executed when the environment could not execute it. Windows-service, firewall, notification and Android-alarm behaviour must be reported as **untested** until run on real Windows 11 and real Android hardware.
7. Never delete or recreate a database. Never reset user data during an update.
8. Any limitation discovered that contradicts this specification must be reported to the owner with a concrete free alternative — not silently worked around.

---

**End of specification v2.0.** Companion document: the technical audit (`IDEAL_Technical_Audit`), which explains every correction and the feasibility reasoning behind it.
