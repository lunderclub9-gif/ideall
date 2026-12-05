using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record VersionRecord(string Id, string DocumentId, int Rev, string SnapshotJson, long CreatedAtUtc, string? CreatedByDevice);

public sealed class VersionService(DatabaseFactory factory)
{
    public VersionRecord Snapshot(DocumentRecord doc, string? createdByDevice = null)
    {
        var id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var snapshot = JsonSerializer.Serialize(doc);
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO document_version(id, document_id, rev, snapshot, created_at, created_by_device) VALUES ($id,$d,$r,$s,$now,$dev);";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$d", doc.Id);
        cmd.Parameters.AddWithValue("$r", doc.Rev);
        cmd.Parameters.AddWithValue("$s", snapshot);
        cmd.Parameters.AddWithValue("$now", now);
        cmd.Parameters.AddWithValue("$dev", (object?)createdByDevice ?? DBNull.Value);
        cmd.ExecuteNonQuery();
        return new VersionRecord(id, doc.Id, doc.Rev, snapshot, now, createdByDevice);
    }

    public IReadOnlyList<VersionRecord> List(string documentId)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, document_id, rev, snapshot, created_at, created_by_device FROM document_version WHERE document_id=$d ORDER BY rev DESC, created_at DESC;";
        cmd.Parameters.AddWithValue("$d", documentId);
        var list = new List<VersionRecord>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new VersionRecord(
            r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetInt64(4),
            r.IsDBNull(5) ? null : r.GetString(5)));
        return list;
    }
}