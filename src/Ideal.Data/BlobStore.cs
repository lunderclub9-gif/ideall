using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed class BlobStore(DatabaseFactory factory, string dataDirectory)
{
    public string BlobsDirectory => Path.Combine(dataDirectory, "blobs");

    public string Store(byte[] content)
    {
        var hash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        var dir = Path.Combine(BlobsDirectory, hash[..2]);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, hash);
        if (!File.Exists(path)) File.WriteAllBytes(path, content);

        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO blob(hash, size_bytes, ref_count, created_at) VALUES ($h,$s,1,$now) " +
                          "ON CONFLICT(hash) DO UPDATE SET ref_count = ref_count + 1;";
        cmd.Parameters.AddWithValue("$h", hash);
        cmd.Parameters.AddWithValue("$s", content.Length);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.ExecuteNonQuery();
        return hash;
    }

    public byte[]? Read(string hash)
    {
        var path = Path.Combine(BlobsDirectory, hash[..2], hash);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public bool Delete(string hash)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE blob SET ref_count = ref_count - 1 WHERE hash=$h;";
        cmd.Parameters.AddWithValue("$h", hash);
        cmd.ExecuteNonQuery();

        using var check = c.CreateCommand();
        check.CommandText = "SELECT ref_count FROM blob WHERE hash=$h;";
        check.Parameters.AddWithValue("$h", hash);
        var rc = check.ExecuteScalar();
        if (rc is null) return false;
        if (Convert.ToInt32(rc) <= 0)
        {
            using var del = c.CreateCommand();
            del.CommandText = "DELETE FROM blob WHERE hash=$h;";
            del.Parameters.AddWithValue("$h", hash);
            del.ExecuteNonQuery();
            var path = Path.Combine(BlobsDirectory, hash[..2], hash);
            try { File.Delete(path); } catch { }
            return true;
        }
        return false;
    }
}

public sealed class AttachmentService(DatabaseFactory factory, BlobStore blobs)
{
    public string Add(string documentId, string name, byte[] content, string? mime = null, string? createdByDevice = null)
    {
        var hash = blobs.Store(content);
        var id = Guid.NewGuid().ToString("N");
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO attachment(id, document_id, blob_hash, name, mime, size_bytes, created_at, created_by_device) VALUES ($id,$d,$h,$n,$m,$s,$now,$dev);";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$d", documentId);
        cmd.Parameters.AddWithValue("$h", hash);
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$m", (object?)mime ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$s", content.Length);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$dev", (object?)createdByDevice ?? DBNull.Value);
        cmd.ExecuteNonQuery();
        return id;
    }

    public IReadOnlyList<(string Id, string Name, string Hash, long Size, string? Mime)> List(string documentId)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, name, blob_hash, size_bytes, mime FROM attachment WHERE document_id=$d ORDER BY created_at;";
        cmd.Parameters.AddWithValue("$d", documentId);
        var list = new List<(string, string, string, long, string?)>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.IsDBNull(4) ? null : r.GetString(4)));
        return list;
    }

    public bool Delete(string attachmentId)
    {
        string? hash = null;
        using (var c = factory.Open())
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT blob_hash FROM attachment WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", attachmentId);
            hash = cmd.ExecuteScalar() as string;
            if (hash is null) return false;
            using var del = c.CreateCommand();
            del.CommandText = "DELETE FROM attachment WHERE id=$id;";
            del.Parameters.AddWithValue("$id", attachmentId);
            del.ExecuteNonQuery();
        }
        if (hash is not null) blobs.Delete(hash);
        return true;
    }
}