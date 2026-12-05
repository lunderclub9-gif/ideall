using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public static class Migrations
{
    public const int CurrentVersion = 15;

    private static readonly (int Version, string Description, string Sql)[] Steps =
    {
        (1, "phase0-core", """
            CREATE TABLE IF NOT EXISTS document (
                id                TEXT PRIMARY KEY,
                title             TEXT NOT NULL,
                folder            TEXT NULL,
                doc_type          TEXT NULL,
                rev               INTEGER NOT NULL DEFAULT 1,
                seq               INTEGER NOT NULL DEFAULT 0,
                updated_at        INTEGER NOT NULL,
                deleted_at        INTEGER NULL,
                created_by_device TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_document_seq ON document(seq);
            CREATE INDEX IF NOT EXISTS ix_document_folder ON document(folder);

            CREATE TABLE IF NOT EXISTS change_log (
                seq         INTEGER PRIMARY KEY AUTOINCREMENT,
                entity_type TEXT NOT NULL,
                entity_id   TEXT NOT NULL,
                op          TEXT NOT NULL,
                rev         INTEGER NOT NULL,
                device_id   TEXT NOT NULL,
                payload     TEXT NOT NULL,
                created_at  INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_change_entity ON change_log(entity_type, entity_id);

            CREATE TABLE IF NOT EXISTS applied_op (
                op_id      TEXT PRIMARY KEY,
                device_id  TEXT NOT NULL,
                applied_at INTEGER NOT NULL,
                seq        INTEGER NULL
            );

            CREATE TABLE IF NOT EXISTS conflict (
                id             TEXT PRIMARY KEY,
                entity_type    TEXT NOT NULL,
                entity_id      TEXT NOT NULL,
                base_rev       INTEGER NOT NULL,
                local_payload  TEXT NULL,
                remote_payload TEXT NULL,
                device_id      TEXT NOT NULL,
                created_at     INTEGER NOT NULL,
                resolved_at    INTEGER NULL
            );

            CREATE TABLE IF NOT EXISTS device (
                id            TEXT PRIMARY KEY,
                name          TEXT NOT NULL,
                fingerprint   TEXT NOT NULL,
                status        TEXT NOT NULL,
                paired_at     INTEGER NOT NULL,
                last_seen_at  INTEGER NULL,
                last_sync_at  INTEGER NULL,
                app_version   TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS app_setting (
                key        TEXT PRIMARY KEY,
                value      TEXT NOT NULL,
                updated_at INTEGER NOT NULL
            );
            """),

        (2, "phase2-document-core", """
            CREATE TABLE IF NOT EXISTS folder (
                id          TEXT PRIMARY KEY,
                parent_id   TEXT NULL REFERENCES folder(id) ON DELETE CASCADE,
                name        TEXT NOT NULL,
                depth       INTEGER NOT NULL DEFAULT 0,
                created_at  INTEGER NOT NULL,
                updated_at  INTEGER NOT NULL,
                deleted_at  INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS ix_folder_parent ON folder(parent_id);

            CREATE TABLE IF NOT EXISTS category (
                id    TEXT PRIMARY KEY,
                name  TEXT NOT NULL UNIQUE,
                color TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS document_type (
                id     TEXT PRIMARY KEY,
                name   TEXT NOT NULL UNIQUE,
                schema TEXT NOT NULL DEFAULT '{}'
            );

            CREATE TABLE IF NOT EXISTS document_category (
                document_id TEXT NOT NULL REFERENCES document(id) ON DELETE CASCADE,
                category_id TEXT NOT NULL REFERENCES category(id) ON DELETE CASCADE,
                PRIMARY KEY (document_id, category_id)
            );

            CREATE TABLE IF NOT EXISTS document_field (
                document_id TEXT NOT NULL REFERENCES document(id) ON DELETE CASCADE,
                key         TEXT NOT NULL,
                value       TEXT NULL,
                PRIMARY KEY (document_id, key)
            );

            CREATE TABLE IF NOT EXISTS document_version (
                id                TEXT PRIMARY KEY,
                document_id       TEXT NOT NULL REFERENCES document(id) ON DELETE CASCADE,
                rev               INTEGER NOT NULL,
                snapshot          TEXT NOT NULL,
                created_at        INTEGER NOT NULL,
                created_by_device TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_version_doc ON document_version(document_id, rev);

            CREATE TABLE IF NOT EXISTS attachment (
                id                TEXT PRIMARY KEY,
                document_id       TEXT NOT NULL REFERENCES document(id) ON DELETE CASCADE,
                blob_hash         TEXT NOT NULL,
                name              TEXT NOT NULL,
                mime              TEXT NULL,
                size_bytes        INTEGER NOT NULL DEFAULT 0,
                created_at        INTEGER NOT NULL,
                created_by_device TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_attachment_doc ON attachment(document_id);
            CREATE INDEX IF NOT EXISTS ix_attachment_hash ON attachment(blob_hash);

            CREATE TABLE IF NOT EXISTS blob (
                hash       TEXT PRIMARY KEY,
                size_bytes INTEGER NOT NULL,
                ref_count  INTEGER NOT NULL DEFAULT 1,
                created_at INTEGER NOT NULL
            );

            CREATE VIRTUAL TABLE IF NOT EXISTS document_fts USING fts5(
                title, folder, doc_type, content,
                content='document', content_rowid='rowid',
                tokenize='unicode61 remove_diacritics 2'
            );

            CREATE TRIGGER IF NOT EXISTS document_fts_ai AFTER INSERT ON document BEGIN
                INSERT INTO document_fts(rowid, title, folder, doc_type, content)
                VALUES (new.rowid, new.title, new.folder, new.doc_type, '');
            END;
            CREATE TRIGGER IF NOT EXISTS document_fts_ad AFTER DELETE ON document BEGIN
                INSERT INTO document_fts(document_fts, rowid, title, folder, doc_type, content)
                VALUES ('delete', old.rowid, old.title, old.folder, old.doc_type, '');
            END;
            CREATE TRIGGER IF NOT EXISTS document_fts_au AFTER UPDATE ON document BEGIN
                INSERT INTO document_fts(document_fts, rowid, title, folder, doc_type, content)
                VALUES ('delete', old.rowid, old.title, old.folder, old.doc_type, '');
                INSERT INTO document_fts(rowid, title, folder, doc_type, content)
                VALUES (new.rowid, new.title, new.folder, new.doc_type, '');
            END;
            """),

        (3, "phase3-business-modules", """
            CREATE TABLE IF NOT EXISTS client (
                id         TEXT PRIMARY KEY,
                name       TEXT NOT NULL,
                email      TEXT NULL,
                phone      TEXT NULL,
                address    TEXT NULL,
                notes      TEXT NULL,
                created_at INTEGER NOT NULL,
                updated_at INTEGER NOT NULL,
                deleted_at INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS ix_client_name ON client(name);

            CREATE TABLE IF NOT EXISTS supplier (
                id         TEXT PRIMARY KEY,
                name       TEXT NOT NULL,
                email      TEXT NULL,
                phone      TEXT NULL,
                address    TEXT NULL,
                notes      TEXT NULL,
                created_at INTEGER NOT NULL,
                updated_at INTEGER NOT NULL,
                deleted_at INTEGER NULL
            );

            CREATE TABLE IF NOT EXISTS contract (
                id          TEXT PRIMARY KEY,
                client_id   TEXT REFERENCES client(id),
                title       TEXT NOT NULL,
                status      TEXT NOT NULL DEFAULT 'draft',
                amount      REAL NULL,
                currency    TEXT NULL,
                start_date  INTEGER NULL,
                end_date    INTEGER NULL,
                notes       TEXT NULL,
                created_at  INTEGER NOT NULL,
                updated_at  INTEGER NOT NULL,
                deleted_at  INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS ix_contract_client ON contract(client_id);
            CREATE INDEX IF NOT EXISTS ix_contract_end ON contract(end_date);

            CREATE TABLE IF NOT EXISTS invoice (
                id          TEXT PRIMARY KEY,
                number      TEXT NULL,
                client_id   TEXT REFERENCES client(id),
                supplier_id TEXT REFERENCES supplier(id),
                status      TEXT NOT NULL DEFAULT 'draft',
                amount      REAL NOT NULL DEFAULT 0,
                currency    TEXT NULL,
                issued_at   INTEGER NULL,
                due_at      INTEGER NULL,
                paid_at     INTEGER NULL,
                notes       TEXT NULL,
                created_at  INTEGER NOT NULL,
                updated_at  INTEGER NOT NULL,
                deleted_at  INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS ix_invoice_due ON invoice(due_at);
            CREATE INDEX IF NOT EXISTS ix_invoice_status ON invoice(status);

            CREATE TABLE IF NOT EXISTS vehicle (
                id                  TEXT PRIMARY KEY,
                client_id           TEXT REFERENCES client(id),
                plate               TEXT NOT NULL,
                make                TEXT NULL,
                model               TEXT NULL,
                year                INTEGER NULL,
                insurance_expiry    INTEGER NULL,
                inspection_expiry   INTEGER NULL,
                notes               TEXT NULL,
                created_at          INTEGER NOT NULL,
                updated_at          INTEGER NOT NULL,
                deleted_at          INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS ix_vehicle_plate ON vehicle(plate);
            """),

        (4, "phase4-reminders", """
            CREATE TABLE IF NOT EXISTS reminder_rule (
                id          TEXT PRIMARY KEY,
                title       TEXT NOT NULL,
                description TEXT NULL,
                rrule       TEXT NOT NULL,
                start_at    INTEGER NOT NULL,
                end_at      INTEGER NULL,
                document_id TEXT REFERENCES document(id),
                client_id   TEXT REFERENCES client(id),
                vehicle_id  TEXT REFERENCES vehicle(id),
                created_at  INTEGER NOT NULL,
                updated_at  INTEGER NOT NULL,
                deleted_at  INTEGER NULL
            );

            CREATE TABLE IF NOT EXISTS reminder_occurrence (
                id            TEXT PRIMARY KEY,
                rule_id       TEXT NOT NULL REFERENCES reminder_rule(id) ON DELETE CASCADE,
                due_at        INTEGER NOT NULL,
                status        TEXT NOT NULL DEFAULT 'pending',
                snoozed_until INTEGER NULL,
                completed_at  INTEGER NULL,
                created_at    INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_occ_due ON reminder_occurrence(due_at);
            CREATE INDEX IF NOT EXISTS ix_occ_status ON reminder_occurrence(status);
            CREATE INDEX IF NOT EXISTS ix_occ_rule ON reminder_occurrence(rule_id, due_at);
            """)
        ,

        (5, "phase6-backup-run", """
            CREATE TABLE IF NOT EXISTS backup_run (
                id           TEXT PRIMARY KEY,
                started_at   INTEGER NOT NULL,
                finished_at  INTEGER NULL,
                kind         TEXT NOT NULL,
                size_bytes   INTEGER NOT NULL DEFAULT 0,
                sha256       TEXT NULL,
                status       TEXT NOT NULL,
                error        TEXT NULL,
                verified_at  INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS ix_backup_run_started ON backup_run(started_at);
            """),

        (6, "phase7-employees-projects-sites", """
            CREATE TABLE IF NOT EXISTS employee (
                id TEXT PRIMARY KEY, first_name TEXT NOT NULL, last_name TEXT NOT NULL,
                job_title TEXT NULL, email TEXT NULL, phone TEXT NULL, address TEXT NULL,
                emergency_name TEXT NULL, emergency_phone TEXT NULL, bank_details TEXT NULL,
                insurance_details TEXT NULL, photo_blob_id TEXT NULL, status TEXT NOT NULL DEFAULT 'active',
                notes TEXT NULL, created_at INTEGER NOT NULL, updated_at INTEGER NOT NULL, deleted_at INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS ix_employee_name ON employee(last_name, first_name);
            CREATE INDEX IF NOT EXISTS ix_employee_status ON employee(status);

            CREATE TABLE IF NOT EXISTS construction_site (
                id TEXT PRIMARY KEY, name TEXT NOT NULL, address TEXT NULL, city TEXT NULL,
                postal_code TEXT NULL, latitude REAL NULL, longitude REAL NULL, notes TEXT NULL,
                created_at INTEGER NOT NULL, updated_at INTEGER NOT NULL, deleted_at INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS ix_site_name ON construction_site(name);

            CREATE TABLE IF NOT EXISTS project (
                id TEXT PRIMARY KEY, name TEXT NOT NULL, client_id TEXT NULL REFERENCES client(id),
                site_id TEXT NULL REFERENCES construction_site(id), manager_employee_id TEXT NULL REFERENCES employee(id),
                start_date INTEGER NULL, end_date INTEGER NULL, budget REAL NULL, currency TEXT NULL,
                status TEXT NOT NULL DEFAULT 'planned', progress INTEGER NOT NULL DEFAULT 0, notes TEXT NULL,
                created_at INTEGER NOT NULL, updated_at INTEGER NOT NULL, deleted_at INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS ix_project_name ON project(name);
            CREATE INDEX IF NOT EXISTS ix_project_status ON project(status);
            CREATE INDEX IF NOT EXISTS ix_project_client ON project(client_id);

            CREATE TABLE IF NOT EXISTS project_team (
                project_id TEXT NOT NULL REFERENCES project(id) ON DELETE CASCADE,
                employee_id TEXT NOT NULL REFERENCES employee(id), role TEXT NULL, is_leader INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY(project_id, employee_id)
            );
            """),

        (7, "phase8-entity-attachments", """
            CREATE TABLE IF NOT EXISTS entity_attachment (
                id TEXT PRIMARY KEY,
                entity_type TEXT NOT NULL CHECK(entity_type IN ('employee','project','site')),
                entity_id TEXT NOT NULL,
                blob_hash TEXT NOT NULL REFERENCES blob(hash),
                name TEXT NOT NULL,
                mime TEXT NULL,
                size_bytes INTEGER NOT NULL,
                created_at INTEGER NOT NULL,
                created_by_device TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_entity_attachment_owner ON entity_attachment(entity_type, entity_id, created_at);
            CREATE INDEX IF NOT EXISTS ix_entity_attachment_blob ON entity_attachment(blob_hash);
            """),

        (8, "phase9-site-status-progress", """
            ALTER TABLE construction_site ADD COLUMN status TEXT NOT NULL DEFAULT 'active';
            ALTER TABLE construction_site ADD COLUMN progress INTEGER NOT NULL DEFAULT 0;
            CREATE INDEX IF NOT EXISTS ix_site_status ON construction_site(status);
            """),

        (9, "phase10-site-status-normalization", """
            UPDATE construction_site SET status='active' WHERE status IS NULL OR trim(status)='';
            UPDATE construction_site SET progress=0 WHERE progress IS NULL OR progress < 0 OR progress > 100;
            """),

        (10, "phase11-contracts", """
            ALTER TABLE contract ADD COLUMN contract_number TEXT NULL;
            ALTER TABLE contract ADD COLUMN project_id TEXT NULL REFERENCES project(id);
            ALTER TABLE contract ADD COLUMN site_id TEXT NULL REFERENCES construction_site(id);
            CREATE UNIQUE INDEX IF NOT EXISTS ux_contract_number ON contract(contract_number COLLATE NOCASE) WHERE contract_number IS NOT NULL AND trim(contract_number) <> '';
            CREATE INDEX IF NOT EXISTS ix_contract_project ON contract(project_id);
            CREATE INDEX IF NOT EXISTS ix_contract_site ON contract(site_id);
            ALTER TABLE entity_attachment RENAME TO entity_attachment_legacy;
            CREATE TABLE entity_attachment (
                id TEXT PRIMARY KEY,
                entity_type TEXT NOT NULL CHECK(entity_type IN ('employee','project','site','contract')),
                entity_id TEXT NOT NULL,
                blob_hash TEXT NOT NULL REFERENCES blob(hash),
                name TEXT NOT NULL,
                mime TEXT NULL,
                size_bytes INTEGER NOT NULL,
                created_at INTEGER NOT NULL,
                created_by_device TEXT NULL
            );
            INSERT INTO entity_attachment(id,entity_type,entity_id,blob_hash,name,mime,size_bytes,created_at,created_by_device)
                SELECT id,entity_type,entity_id,blob_hash,name,mime,size_bytes,created_at,created_by_device FROM entity_attachment_legacy;
            DROP TABLE entity_attachment_legacy;
            CREATE INDEX IF NOT EXISTS ix_entity_attachment_owner ON entity_attachment(entity_type, entity_id, created_at);
            CREATE INDEX IF NOT EXISTS ix_entity_attachment_blob ON entity_attachment(blob_hash);
            """),

        (11, "phase12-invoicing-finance", """
            ALTER TABLE invoice ADD COLUMN invoice_type TEXT NOT NULL DEFAULT 'invoice';
            ALTER TABLE invoice ADD COLUMN invoice_number TEXT NULL;
            ALTER TABLE invoice ADD COLUMN contract_id TEXT NULL REFERENCES contract(id);
            ALTER TABLE invoice ADD COLUMN project_id TEXT NULL REFERENCES project(id);
            ALTER TABLE invoice ADD COLUMN ht_amount TEXT NOT NULL DEFAULT '0.00';
            ALTER TABLE invoice ADD COLUMN tva_rate TEXT NOT NULL DEFAULT '19.00';
            ALTER TABLE invoice ADD COLUMN tva_amount TEXT NOT NULL DEFAULT '0.00';
            ALTER TABLE invoice ADD COLUMN ttc_amount TEXT NOT NULL DEFAULT '0.00';
            UPDATE invoice SET ht_amount=printf('%.2f',amount),ttc_amount=printf('%.2f',amount),tva_amount='0.00';
            CREATE UNIQUE INDEX IF NOT EXISTS ux_invoice_number ON invoice(invoice_number COLLATE NOCASE) WHERE invoice_number IS NOT NULL AND trim(invoice_number) <> '';
            CREATE INDEX IF NOT EXISTS ix_invoice_type_status ON invoice(invoice_type,status);
            CREATE INDEX IF NOT EXISTS ix_invoice_client ON invoice(client_id);
            CREATE INDEX IF NOT EXISTS ix_invoice_project ON invoice(project_id);
            CREATE TABLE IF NOT EXISTS invoice_payment (
                id TEXT PRIMARY KEY,
                invoice_id TEXT NOT NULL REFERENCES invoice(id) ON DELETE CASCADE,
                amount TEXT NOT NULL,
                paid_at INTEGER NOT NULL,
                method TEXT NULL,
                reference TEXT NULL,
                notes TEXT NULL,
                created_at INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_invoice_payment_invoice ON invoice_payment(invoice_id,paid_at);
            CREATE TABLE IF NOT EXISTS invoice_line (
                id TEXT PRIMARY KEY,
                invoice_id TEXT NOT NULL REFERENCES invoice(id) ON DELETE CASCADE,
                description TEXT NOT NULL,
                quantity TEXT NOT NULL,
                unit_price_ht TEXT NOT NULL,
                line_total_ht TEXT NOT NULL,
                position INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS ix_invoice_line_invoice ON invoice_line(invoice_id,position);
            """),

        (12, "phase13-fleet-assets", """
            CREATE TABLE IF NOT EXISTS fleet_asset (
                id TEXT PRIMARY KEY,
                asset_type TEXT NOT NULL CHECK(asset_type IN ('vehicle','equipment')),
                name TEXT NOT NULL,
                registration TEXT NULL,
                make TEXT NULL,
                model TEXT NULL,
                serial_number TEXT NULL,
                ownership_type TEXT NOT NULL DEFAULT 'company',
                owner_name TEXT NULL,
                assigned_employee_id TEXT NULL REFERENCES employee(id),
                project_id TEXT NULL REFERENCES project(id),
                status TEXT NOT NULL DEFAULT 'available',
                maintenance_due INTEGER NULL,
                insurance_expiry INTEGER NULL,
                inspection_expiry INTEGER NULL,
                purchase_date INTEGER NULL,
                purchase_value TEXT NULL,
                notes TEXT NULL,
                created_at INTEGER NOT NULL,
                updated_at INTEGER NOT NULL,
                deleted_at INTEGER NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS ux_fleet_registration ON fleet_asset(registration COLLATE NOCASE) WHERE registration IS NOT NULL AND trim(registration)<>'';
            CREATE INDEX IF NOT EXISTS ix_fleet_type_status ON fleet_asset(asset_type,status);
            CREATE INDEX IF NOT EXISTS ix_fleet_assignment ON fleet_asset(assigned_employee_id,project_id);
            CREATE TABLE IF NOT EXISTS asset_expense (
                id TEXT PRIMARY KEY,
                asset_id TEXT NOT NULL REFERENCES fleet_asset(id) ON DELETE CASCADE,
                amount TEXT NOT NULL,
                expense_date INTEGER NOT NULL,
                category TEXT NOT NULL,
                supplier TEXT NULL,
                notes TEXT NULL,
                created_at INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_asset_expense_asset ON asset_expense(asset_id,expense_date);
            ALTER TABLE entity_attachment RENAME TO entity_attachment_previous;
            CREATE TABLE entity_attachment (
                id TEXT PRIMARY KEY,
                entity_type TEXT NOT NULL CHECK(entity_type IN ('employee','project','site','contract','vehicle','equipment')),
                entity_id TEXT NOT NULL,
                blob_hash TEXT NOT NULL REFERENCES blob(hash),
                name TEXT NOT NULL,
                mime TEXT NULL,
                size_bytes INTEGER NOT NULL,
                created_at INTEGER NOT NULL,
                created_by_device TEXT NULL
            );
            INSERT INTO entity_attachment(id,entity_type,entity_id,blob_hash,name,mime,size_bytes,created_at,created_by_device)
                SELECT id,entity_type,entity_id,blob_hash,name,mime,size_bytes,created_at,created_by_device FROM entity_attachment_previous;
            DROP TABLE entity_attachment_previous;
            CREATE INDEX IF NOT EXISTS ix_entity_attachment_owner ON entity_attachment(entity_type, entity_id, created_at);
            CREATE INDEX IF NOT EXISTS ix_entity_attachment_blob ON entity_attachment(blob_hash);
            """),

        (13, "phase14-calendar-notifications", """
            ALTER TABLE reminder_rule ADD COLUMN source_type TEXT NULL;
            ALTER TABLE reminder_rule ADD COLUMN source_id TEXT NULL;
            ALTER TABLE reminder_rule ADD COLUMN event_type TEXT NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS ux_reminder_source_event ON reminder_rule(source_type,source_id,event_type) WHERE source_type IS NOT NULL AND source_id IS NOT NULL AND event_type IS NOT NULL;
            CREATE TABLE IF NOT EXISTS notification (
                id TEXT PRIMARY KEY,
                occurrence_id TEXT NOT NULL UNIQUE REFERENCES reminder_occurrence(id) ON DELETE CASCADE,
                title TEXT NOT NULL,
                body TEXT NULL,
                due_at INTEGER NOT NULL,
                status TEXT NOT NULL DEFAULT 'unread',
                read_at INTEGER NULL,
                created_at INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_notification_status_due ON notification(status,due_at);
            """)
        ,
        (14, "phase15-reminder-recurrence-and-delivery", """
            ALTER TABLE reminder_rule ADD COLUMN time_zone_id TEXT NOT NULL DEFAULT 'UTC';
            ALTER TABLE reminder_rule ADD COLUMN priority TEXT NOT NULL DEFAULT 'normal';
            ALTER TABLE reminder_rule ADD COLUMN category TEXT NULL;
            ALTER TABLE reminder_rule ADD COLUMN labels_json TEXT NOT NULL DEFAULT '[]';
            ALTER TABLE reminder_rule ADD COLUMN archived_at INTEGER NULL;
            ALTER TABLE reminder_occurrence ADD COLUMN occurrence_key TEXT NULL;
            UPDATE reminder_occurrence SET occurrence_key = rule_id || ':' || due_at || CASE WHEN id = (SELECT MIN(existing.id) FROM reminder_occurrence existing WHERE existing.rule_id = reminder_occurrence.rule_id AND existing.due_at = reminder_occurrence.due_at) THEN '' ELSE ':' || id END WHERE occurrence_key IS NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS ux_reminder_occurrence_key ON reminder_occurrence(occurrence_key) WHERE occurrence_key IS NOT NULL;
            ALTER TABLE notification ADD COLUMN delivery_state TEXT NOT NULL DEFAULT 'pending';
            ALTER TABLE notification ADD COLUMN delivered_at INTEGER NULL;
            CREATE TABLE IF NOT EXISTS reminder_history (
                id TEXT PRIMARY KEY,
                rule_id TEXT NOT NULL REFERENCES reminder_rule(id) ON DELETE CASCADE,
                occurrence_id TEXT NULL REFERENCES reminder_occurrence(id) ON DELETE SET NULL,
                action TEXT NOT NULL,
                details_json TEXT NOT NULL DEFAULT '{}',
                created_at INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_reminder_history_rule ON reminder_history(rule_id,created_at);
            """)
        ,
        (15, "phase16-tasks-and-reminder-attachments", """
            CREATE TABLE IF NOT EXISTS task (
                id TEXT PRIMARY KEY,
                title TEXT NOT NULL,
                description TEXT NULL,
                due_at INTEGER NULL,
                priority TEXT NOT NULL DEFAULT 'normal' CHECK(priority IN ('low','normal','high','urgent')),
                category TEXT NULL,
                status TEXT NOT NULL DEFAULT 'open' CHECK(status IN ('open','completed')),
                reminder_id TEXT NULL REFERENCES reminder_rule(id) ON DELETE SET NULL,
                created_at INTEGER NOT NULL,
                updated_at INTEGER NOT NULL,
                completed_at INTEGER NULL,
                archived_at INTEGER NULL,
                deleted_at INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS ix_task_due_status ON task(status,due_at);
            CREATE INDEX IF NOT EXISTS ix_task_category ON task(category);
            CREATE TABLE IF NOT EXISTS task_history (
                id TEXT PRIMARY KEY,
                task_id TEXT NOT NULL REFERENCES task(id) ON DELETE CASCADE,
                action TEXT NOT NULL,
                details_json TEXT NOT NULL DEFAULT '{}',
                created_at INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_task_history_task ON task_history(task_id,created_at);
            DROP INDEX IF EXISTS ix_entity_attachment_owner;
            DROP INDEX IF EXISTS ix_entity_attachment_blob;
            ALTER TABLE entity_attachment RENAME TO entity_attachment_previous;
            CREATE TABLE entity_attachment (
                id TEXT PRIMARY KEY,
                entity_type TEXT NOT NULL CHECK(entity_type IN ('employee','project','site','contract','vehicle','equipment','reminder','task')),
                entity_id TEXT NOT NULL,
                blob_hash TEXT NOT NULL REFERENCES blob(hash),
                name TEXT NOT NULL,
                mime TEXT NULL,
                size_bytes INTEGER NOT NULL,
                created_at INTEGER NOT NULL,
                created_by_device TEXT NULL
            );
            INSERT INTO entity_attachment(id,entity_type,entity_id,blob_hash,name,mime,size_bytes,created_at,created_by_device)
                SELECT id,entity_type,entity_id,blob_hash,name,mime,size_bytes,created_at,created_by_device FROM entity_attachment_previous;
            DROP TABLE entity_attachment_previous;
            CREATE INDEX IF NOT EXISTS ix_entity_attachment_owner ON entity_attachment(entity_type,entity_id,created_at);
            CREATE INDEX IF NOT EXISTS ix_entity_attachment_blob ON entity_attachment(blob_hash);
            """)

    };

    public static int GetVersion(SqliteConnection connection)
    {
        using var exists = connection.CreateCommand();
        exists.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='schema_version';";
        if (Convert.ToInt64(exists.ExecuteScalar()) == 0) return 0;

        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_version;";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public static IReadOnlyList<int> Migrate(SqliteConnection connection)
    {
        using (var bootstrap = connection.CreateCommand())
        {
            bootstrap.CommandText =
                "CREATE TABLE IF NOT EXISTS schema_version (" +
                "version INTEGER PRIMARY KEY, applied_at INTEGER NOT NULL, description TEXT NOT NULL);";
            bootstrap.ExecuteNonQuery();
        }

        var current = GetVersion(connection);
        var applied = new List<int>();

        foreach (var (version, description, sql) in Steps.Where(s => s.Version > current).OrderBy(s => s.Version))
        {
            using var tx = connection.BeginTransaction();
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }

            using (var record = connection.CreateCommand())
            {
                record.Transaction = tx;
                record.CommandText =
                    "INSERT INTO schema_version(version, applied_at, description) VALUES ($v, $t, $d);";
                record.Parameters.AddWithValue("$v", version);
                record.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                record.Parameters.AddWithValue("$d", description);
                record.ExecuteNonQuery();
            }

            tx.Commit();
            applied.Add(version);
        }

        return applied;
    }

    public static void Migrate(DatabaseFactory factory)
    {
        using var connection = factory.Open();
        Migrate(connection);
    }
}
