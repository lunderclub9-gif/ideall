# IDEAL — Database Schema (implemented: schema v1)

Engine: SQLCipher 4 (AES-256). Every connection sets, in this order:

```sql
PRAGMA key = "x'<64 hex chars>'";   -- raw 32-byte key, never a passphrase
PRAGMA cipher_memory_security = ON;
PRAGMA journal_mode = WAL;
PRAGMA synchronous = NORMAL;
PRAGMA foreign_keys = ON;
PRAGMA busy_timeout = 5000;
```

Conventions: UTC epoch milliseconds for all timestamps; soft deletion via `deleted_at`; no `ON DELETE CASCADE` on user content; forward-only numbered migrations recorded in `schema_version`.

## v1 tables

### `document`

| Column | Type | Notes |
|---|---|---|
| `id` | TEXT PK | UUID (UUIDv7 at Phase 2) |
| `title` | TEXT NOT NULL | |
| `folder`, `doc_type` | TEXT NULL | reserved for the folder/category model |
| `rev` | INTEGER NOT NULL DEFAULT 1 | per-record revision, server-assigned |
| `seq` | INTEGER NOT NULL DEFAULT 0 | sequence of the last change to this record |
| `updated_at` | INTEGER NOT NULL | UTC ms |
| `deleted_at` | INTEGER NULL | tombstone |
| `created_by_device` | TEXT NOT NULL | device id or `local` |

Indexes: `ix_document_seq`, `ix_document_folder`.

### `change_log`

`seq INTEGER PRIMARY KEY AUTOINCREMENT`, `entity_type`, `entity_id`, `op` (`create|update|delete`), `rev`, `device_id`, `payload` (JSON), `created_at`.
The autoincrement sequence is the pull cursor: devices persist the last `seq` they applied.

### `applied_op`

`op_id TEXT PRIMARY KEY`, `device_id`, `applied_at`, `seq`.
Makes pushes idempotent: a retried operation is answered `duplicate` and changes nothing.

### `conflict`

`id`, `entity_type`, `entity_id`, `base_rev`, `local_payload`, `remote_payload`, `device_id`, `created_at`, `resolved_at`.
Inserted instead of applying a stale write. Nothing is overwritten.

### `device`

`id`, `name`, `fingerprint`, `status` (`active|suspended|revoked`), `paired_at`, `last_seen_at`, `last_sync_at`, `app_version`.

### `app_setting`

`key TEXT PRIMARY KEY`, `value`, `updated_at`.

### `schema_version`

`version INTEGER PRIMARY KEY`, `applied_at`, `description`.

## Not yet implemented (specified in the v2 spec §4.2)

Folders, categories, document types, custom field definitions/values, versions, attachments and the content-addressed `blob`/`ref_count` model, contracts, invoices, vehicles, clients, suppliers, reminders and materialised `reminder_occurrence`, calendar events, `sync_cursor`, `tombstone`, `backup_run`, `update_history`, `audit_log`, FTS5 search index.

## Migration rules

1. Forward-only, numbered, transactional, recorded in `schema_version`.
2. A pre-migration backup is mandatory (Phase 6 wiring; the restore path already proves the mechanism).
3. N-1 → N must be tested against a fixture database before merge.
4. Destructive changes use expand → migrate → contract across two releases.


## Audit 2026-12-05 — cohérence des blobs

La table `blob.hash` reste l’identité SHA-256 du contenu en clair ; le fichier correspondant sous `blobs/<prefix>/<hash>` est désormais chiffré AES-GCM. `AttachmentService` compense l’incrément de `ref_count` si la création de la ligne `attachment` échoue. La suppression de la ligne décrémente le compteur dans une transaction ; la suppression physique du fichier est effectuée après commit. Une future tâche de garbage collection devra traiter les fichiers orphelins après crash.
