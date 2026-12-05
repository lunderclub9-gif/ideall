using System.Text.Json;
using Ideal.Contracts;
using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record DocumentRecord(
    string Id, string Title, string? Folder, string? DocType,
    int Rev, long Seq, long UpdatedAt, long? DeletedAt, string CreatedByDevice);

public sealed record ApplyOutcome(string Status, long Seq, int Rev, string? ConflictId, DocumentRecord? ServerDocument);

/// <summary>
/// The single writer of document rows. Every mutation appends a change_log row and
/// takes a server-assigned seq, which is what makes pull ordering independent of
/// device clocks (spec v2 §5.1, §5.4).
/// </summary>
public sealed class DocumentService(DatabaseFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public int Count(bool includeDeleted = false)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = includeDeleted
            ? "SELECT count(*) FROM document;"
            : "SELECT count(*) FROM document WHERE deleted_at IS NULL;";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public long CurrentSeq()
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(seq), 0) FROM change_log;";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public DocumentRecord? Get(string id)
    {
        using var c = factory.Open();
        return Get(c, id);
    }

    private static DocumentRecord? Get(SqliteConnection c, string id)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText =
            "SELECT id, title, folder, doc_type, rev, seq, updated_at, deleted_at, created_by_device " +
            "FROM document WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? Read(r) : null;
    }

    public IReadOnlyList<DocumentRecord> List(int limit = 100, int offset = 0, bool includeDeleted = false)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText =
            "SELECT id, title, folder, doc_type, rev, seq, updated_at, deleted_at, created_by_device " +
            "FROM document " + (includeDeleted ? "" : "WHERE deleted_at IS NULL ") +
            "ORDER BY updated_at DESC, id LIMIT $limit OFFSET $offset;";
        cmd.Parameters.AddWithValue("$limit", limit);
        cmd.Parameters.AddWithValue("$offset", offset);

        var list = new List<DocumentRecord>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(Read(r));
        return list;
    }

    public IReadOnlyList<DocumentRecord> ListDeleted(int limit = 100, int offset = 0)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText =
            "SELECT id, title, folder, doc_type, rev, seq, updated_at, deleted_at, created_by_device " +
            "FROM document WHERE deleted_at IS NOT NULL ORDER BY deleted_at DESC, id LIMIT $limit OFFSET $offset;";
        cmd.Parameters.AddWithValue("$limit", limit);
        cmd.Parameters.AddWithValue("$offset", offset);
        var list = new List<DocumentRecord>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(Read(r));
        return list;
    }

    public bool Restore(string id)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE document SET deleted_at=NULL, updated_at=$now WHERE id=$id;";
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    public ApplyOutcome Create(string id, string title, string? folder, string? docType, string deviceId, string? opId = null)
    {
        using var c = factory.Open();
        using var tx = c.BeginTransaction();

        if (opId is not null && IsDuplicate(c, tx, opId))
            return new ApplyOutcome("duplicate", 0, 0, null, Get(c, id));

        var existing = Get(c, id);
        if (existing is not null)
        {
            tx.Rollback();
            return new ApplyOutcome("rejected", existing.Seq, existing.Rev, null, existing);
        }

        var now = Now();
        using (var ins = c.CreateCommand())
        {
            ins.Transaction = tx;
            ins.CommandText =
                "INSERT INTO document(id, title, folder, doc_type, rev, seq, updated_at, deleted_at, created_by_device) " +
                "VALUES ($id, $t, $f, $dt, 1, 0, $now, NULL, $dev);";
            ins.Parameters.AddWithValue("$id", id);
            ins.Parameters.AddWithValue("$t", title);
            ins.Parameters.AddWithValue("$f", (object?)folder ?? DBNull.Value);
            ins.Parameters.AddWithValue("$dt", (object?)docType ?? DBNull.Value);
            ins.Parameters.AddWithValue("$now", now);
            ins.Parameters.AddWithValue("$dev", deviceId);
            ins.ExecuteNonQuery();
        }

        var seq = AppendChange(c, tx, "document", id, "create", 1, deviceId, now);
        SetSeq(c, tx, id, seq);
        RecordOp(c, tx, opId, deviceId, seq);
        tx.Commit();

        return new ApplyOutcome("applied", seq, 1, null, new DocumentRecord(id, title, folder, docType, 1, seq, now, null, deviceId));
    }

    public ApplyOutcome Update(string id, string? title, string? folder, string? docType, int baseRev, string deviceId, string? opId = null)
    {
        using var c = factory.Open();
        using var tx = c.BeginTransaction();

        if (opId is not null && IsDuplicate(c, tx, opId))
            return new ApplyOutcome("duplicate", 0, 0, null, Get(c, id));

        var current = Get(c, id);
        if (current is null)
        {
            tx.Rollback();
            return new ApplyOutcome("rejected", 0, 0, null, null);
        }

        // Optimistic concurrency: a stale baseRev is never an overwrite (spec v2 §5.4 step 4).
        if (baseRev != current.Rev)
        {
            var conflictId = RecordConflict(c, tx, id, baseRev, title, current, deviceId);
            tx.Commit();
            return new ApplyOutcome("conflict", current.Seq, current.Rev, conflictId, current);
        }

        var now = Now();
        var newTitle = title ?? current.Title;
        var newFolder = folder ?? current.Folder;
        var newDocType = docType ?? current.DocType;

        using (var up = c.CreateCommand())
        {
            up.Transaction = tx;
            up.CommandText =
                "UPDATE document SET title = $t, folder = $f, doc_type = $dt, rev = rev + 1, updated_at = $now " +
                "WHERE id = $id AND rev = $rev;";
            up.Parameters.AddWithValue("$t", newTitle);
            up.Parameters.AddWithValue("$f", (object?)newFolder ?? DBNull.Value);
            up.Parameters.AddWithValue("$dt", (object?)newDocType ?? DBNull.Value);
            up.Parameters.AddWithValue("$now", now);
            up.Parameters.AddWithValue("$id", id);
            up.Parameters.AddWithValue("$rev", baseRev);
            if (up.ExecuteNonQuery() != 1)
            {
                tx.Rollback();
                return new ApplyOutcome("conflict", current.Seq, current.Rev, null, current);
            }
        }

        var rev = current.Rev + 1;
        var seq = AppendChange(c, tx, "document", id, "update", rev, deviceId, now);
        SetSeq(c, tx, id, seq);
        RecordOp(c, tx, opId, deviceId, seq);
        tx.Commit();

        return new ApplyOutcome("applied", seq, rev, null,
            new DocumentRecord(id, newTitle, newFolder, newDocType, rev, seq, now, null, current.CreatedByDevice));
    }

    public ApplyOutcome Delete(string id, int baseRev, string deviceId, string? opId = null)
    {
        using var c = factory.Open();
        using var tx = c.BeginTransaction();

        if (opId is not null && IsDuplicate(c, tx, opId))
            return new ApplyOutcome("duplicate", 0, 0, null, Get(c, id));

        var current = Get(c, id);
        if (current is null)
        {
            tx.Rollback();
            return new ApplyOutcome("rejected", 0, 0, null, null);
        }

        if (baseRev != current.Rev)
        {
            var conflictId = RecordConflict(c, tx, id, baseRev, null, current, deviceId);
            tx.Commit();
            return new ApplyOutcome("conflict", current.Seq, current.Rev, conflictId, current);
        }

        var now = Now();
        using (var del = c.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "UPDATE document SET deleted_at = $now, rev = rev + 1, updated_at = $now WHERE id = $id;";
            del.Parameters.AddWithValue("$now", now);
            del.Parameters.AddWithValue("$id", id);
            del.ExecuteNonQuery();
        }

        var rev = current.Rev + 1;
        var seq = AppendChange(c, tx, "document", id, "delete", rev, deviceId, now);
        SetSeq(c, tx, id, seq);
        RecordOp(c, tx, opId, deviceId, seq);
        tx.Commit();

        return new ApplyOutcome("applied", seq, rev, null,
            new DocumentRecord(id, current.Title, current.Folder, current.DocType, rev, seq, now, now, current.CreatedByDevice));
    }

    /// <summary>Ordered change feed. Devices persist NextSeq as their cursor.</summary>
    public IReadOnlyList<ChangeDto> ChangesSince(long sinceSeq, int limit = Protocol.MaxChangeBatch)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText =
            "SELECT seq, entity_type, entity_id, op, rev, device_id, created_at FROM change_log " +
            "WHERE seq > $since ORDER BY seq ASC LIMIT $limit;";
        cmd.Parameters.AddWithValue("$since", sinceSeq);
        cmd.Parameters.AddWithValue("$limit", limit);

        var rows = new List<ChangeDto>();
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var entityId = r.GetString(2);
                rows.Add(new ChangeDto
                {
                    Seq = r.GetInt64(0),
                    EntityType = r.GetString(1),
                    EntityId = entityId,
                    Op = r.GetString(3),
                    Rev = r.GetInt32(4),
                    DeviceId = r.GetString(5),
                    CreatedAtUtc = r.GetInt64(6),
                    Document = ToDto(Get(c, entityId))
                });
            }
        }
        return rows;
    }

    public int CountConflicts()
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM conflict WHERE resolved_at IS NULL;";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public int CountDevices()
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM device WHERE status = 'active';";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public void RegisterDevice(string id, string name, string fingerprint, string appVersion = "")
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO device(id, name, fingerprint, status, paired_at, app_version) " +
                          "VALUES ($id, $name, $fingerprint, 'active', $now, $ver);";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$name", string.IsNullOrWhiteSpace(name) ? "Appareil" : name.Trim());
        cmd.Parameters.AddWithValue("$fingerprint", fingerprint);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$ver", appVersion ?? "");
        cmd.ExecuteNonQuery();
    }

    public static DocumentDto ToDto(DocumentRecord? rec) => rec is null ? new DocumentDto() : new DocumentDto
    {
        Id = rec.Id,
        Title = rec.Title,
        Folder = rec.Folder,
        DocType = rec.DocType,
        Rev = rec.Rev,
        Seq = rec.Seq,
        UpdatedAtUtc = rec.UpdatedAt,
        DeletedAtUtc = rec.DeletedAt,
        CreatedByDevice = rec.CreatedByDevice
    };

    // ---------- internals ----------

    private static DocumentRecord Read(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1),
        r.IsDBNull(2) ? null : r.GetString(2),
        r.IsDBNull(3) ? null : r.GetString(3),
        r.GetInt32(4), r.GetInt64(5), r.GetInt64(6),
        r.IsDBNull(7) ? null : r.GetInt64(7),
        r.GetString(8));

    private static bool IsDuplicate(SqliteConnection c, SqliteTransaction tx, string opId)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT count(*) FROM applied_op WHERE op_id = $op;";
        cmd.Parameters.AddWithValue("$op", opId);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    private static void RecordOp(SqliteConnection c, SqliteTransaction tx, string? opId, string deviceId, long seq)
    {
        if (opId is null) return;
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO applied_op(op_id, device_id, applied_at, seq) VALUES ($op, $dev, $now, $seq);";
        cmd.Parameters.AddWithValue("$op", opId);
        cmd.Parameters.AddWithValue("$dev", deviceId);
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.Parameters.AddWithValue("$seq", seq);
        cmd.ExecuteNonQuery();
    }

    private static long AppendChange(SqliteConnection c, SqliteTransaction tx, string entityType, string entityId,
        string op, int rev, string deviceId, long now)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "INSERT INTO change_log(entity_type, entity_id, op, rev, device_id, payload, created_at) " +
            "VALUES ($et, $eid, $op, $rev, $dev, $payload, $now); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$et", entityType);
        cmd.Parameters.AddWithValue("$eid", entityId);
        cmd.Parameters.AddWithValue("$op", op);
        cmd.Parameters.AddWithValue("$rev", rev);
        cmd.Parameters.AddWithValue("$dev", deviceId);
        cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(new { rev, op }, Json));
        cmd.Parameters.AddWithValue("$now", now);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static void SetSeq(SqliteConnection c, SqliteTransaction tx, string id, long seq)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE document SET seq = $seq WHERE id = $id;";
        cmd.Parameters.AddWithValue("$seq", seq);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    private static string RecordConflict(SqliteConnection c, SqliteTransaction tx, string entityId,
        int baseRev, string? attemptedTitle, DocumentRecord current, string deviceId)
    {
        var id = Guid.NewGuid().ToString("N");
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "INSERT INTO conflict(id, entity_type, entity_id, base_rev, local_payload, remote_payload, device_id, created_at) " +
            "VALUES ($id, 'document', $eid, $base, $local, $remote, $dev, $now);";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$eid", entityId);
        cmd.Parameters.AddWithValue("$base", baseRev);
        cmd.Parameters.AddWithValue("$local", JsonSerializer.Serialize(new { title = attemptedTitle }, Json));
        cmd.Parameters.AddWithValue("$remote", JsonSerializer.Serialize(new
        {
            title = current.Title,
            rev = current.Rev
        }, Json));
        cmd.Parameters.AddWithValue("$dev", deviceId);
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.ExecuteNonQuery();
        return id;
    }
}
