using System.Security.Cryptography;
using Ideal.Security;
using Microsoft.Data.Sqlite;

namespace Ideal.Data;

/// <summary>
/// Content-addressed attachment storage. Files are encrypted with the database DEK
/// using the authenticated chunked AES-GCM format. The hash remains the SHA-256 of
/// the plaintext, so deduplication and backup manifests remain stable.
/// </summary>
public sealed class BlobStore
{
    // The server is the single writer; this also serializes the DB/file lifecycle.
    internal static readonly object LifecycleLock = new();
    private readonly DatabaseFactory _factory;
    private readonly byte[] _key;
    private readonly string _dataDirectory;

    public BlobStore(DatabaseFactory factory, string dataDirectory, ReadOnlySpan<byte> encryptionKey)
    {
        if (encryptionKey.Length != 32) throw new ArgumentException("The blob encryption key must be 32 bytes.", nameof(encryptionKey));
        _factory = factory;
        _dataDirectory = dataDirectory;
        _key = encryptionKey.ToArray();
    }

    public string BlobsDirectory => Path.Combine(_dataDirectory, "blobs");

    public string Store(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        lock (LifecycleLock)
        {
        var hash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        var path = GetBlobPath(hash);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        if (!File.Exists(path))
            WriteEncryptedAtomically(path, content);
        else if (Read(hash) is null)
            throw new CryptographicException("Existing attachment blob failed authentication or hash verification.");

        using var c = _factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO blob(hash, size_bytes, ref_count, created_at) VALUES ($h,$s,1,$now) " +
                          "ON CONFLICT(hash) DO UPDATE SET ref_count = ref_count + 1;";
        cmd.Parameters.AddWithValue("$h", hash);
        cmd.Parameters.AddWithValue("$s", content.Length);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.ExecuteNonQuery();
        return hash;
        }
    }

    public byte[]? Read(string hash)
    {
        if (!IsValidHash(hash)) return null;
        var path = GetBlobPath(hash);
        if (!File.Exists(path)) return null;

        try
        {
            var prefix = new byte[4];
            using (var probe = File.OpenRead(path))
            {
                if (probe.Read(prefix, 0, prefix.Length) != prefix.Length) return null;
            }

            byte[] content;
            if (prefix.AsSpan().SequenceEqual("IDL1"u8) || prefix.AsSpan().SequenceEqual("IDL2"u8))
            {
                using var input = File.OpenRead(path);
                using var output = new MemoryStream();
                AesGcmStreamCipher.Decrypt(input, output, _key);
                content = output.ToArray();
            }
            else
            {
                // Legacy Phase 2 blobs were plaintext. Read only for migration, verify
                // their content-addressed identity, then replace them atomically.
                content = File.ReadAllBytes(path);
                MigrateLegacyBlob(path, content, hash);
            }

            var actual = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
            return CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(actual), Convert.FromHexString(hash)) ? content : null;
        }
        catch (CryptographicException) { return null; }
        catch (IOException) { return null; }
        catch (FormatException) { return null; }
    }

    public bool Delete(string hash)
    {
        if (!IsValidHash(hash)) return false;
        lock (LifecycleLock)
        {
        using var c = _factory.Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE blob SET ref_count = ref_count - 1 WHERE hash=$h AND ref_count > 0;";
        cmd.Parameters.AddWithValue("$h", hash);
        if (cmd.ExecuteNonQuery() == 0) return false;

        using var check = c.CreateCommand();
        check.Transaction = tx;
        check.CommandText = "SELECT ref_count FROM blob WHERE hash=$h;";
        check.Parameters.AddWithValue("$h", hash);
        var rc = check.ExecuteScalar();
        var removeFile = rc is not null && Convert.ToInt32(rc) <= 0;
        if (removeFile)
        {
            using var del = c.CreateCommand();
            del.Transaction = tx;
            del.CommandText = "DELETE FROM blob WHERE hash=$h;";
            del.Parameters.AddWithValue("$h", hash);
            del.ExecuteNonQuery();
        }
        tx.Commit();

        if (removeFile)
        {
            try { File.Delete(GetBlobPath(hash)); } catch (IOException) { }
        }
        return true;
        }
    }

    /// <summary>Returns content hashes that have no live attachment reference.</summary>
    public IReadOnlyList<string> FindOrphanedHashes()
    {
        using var c = _factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT b.hash FROM blob b WHERE NOT EXISTS " +
                          "(SELECT 1 FROM attachment a WHERE a.blob_hash=b.hash) AND NOT EXISTS " +
                          "(SELECT 1 FROM entity_attachment ea WHERE ea.blob_hash=b.hash) ORDER BY b.hash;";
        var result = new List<string>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) result.Add(reader.GetString(0));
        return result;
    }

    /// <summary>Removes unreferenced blob rows and their files after a committed DB delete.</summary>
    public int CollectOrphans()
    {
        lock (LifecycleLock)
        {
        var orphans = FindOrphanedHashes();
        if (orphans.Count == 0) return 0;

        using var c = _factory.Open();
        using var tx = c.BeginTransaction();
        foreach (var hash in orphans)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM blob WHERE hash=$h AND NOT EXISTS " +
                              "(SELECT 1 FROM attachment WHERE blob_hash=$h) AND NOT EXISTS " +
                              "(SELECT 1 FROM entity_attachment WHERE blob_hash=$h);";
            cmd.Parameters.AddWithValue("$h", hash);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();

        foreach (var hash in orphans)
        {
            try { File.Delete(GetBlobPath(hash)); } catch (IOException) { }
        }
        return orphans.Count;
        }
    }

    private string GetBlobPath(string hash) => Path.Combine(BlobsDirectory, hash[..2], hash);

    private static bool IsValidHash(string hash) => hash.Length == 64 && hash.All(Uri.IsHexDigit);

    private void WriteEncryptedAtomically(string destination, byte[] content)
    {
        var temporary = destination + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var input = new MemoryStream(content, writable: false))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.WriteThrough))
            {
                AesGcmStreamCipher.Encrypt(input, output, _key);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination, overwrite: false);
        }
        catch (IOException) when (File.Exists(destination))
        {
            // Another writer won the content-addressed race; retain its valid file.
            TryDelete(temporary);
        }
        finally { TryDelete(temporary); }
    }

    private void MigrateLegacyBlob(string path, byte[] content, string expectedHash)
    {
        var actual = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        if (!actual.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new CryptographicException("Blob hash mismatch.");
        var migrated = path + ".migrate-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var input = new MemoryStream(content, writable: false))
            using (var output = new FileStream(migrated, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.WriteThrough))
            {
                AesGcmStreamCipher.Encrypt(input, output, _key);
                output.Flush(flushToDisk: true);
            }
            File.Move(migrated, path, overwrite: true);
        }
        finally { TryDelete(migrated); }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }
}

public sealed class AttachmentService(DatabaseFactory factory, BlobStore blobs)
{
    public string Add(string documentId, string name, byte[] content, string? mime = null, string? createdByDevice = null)
    {
        lock (BlobStore.LifecycleLock)
        {
        var hash = blobs.Store(content);
        var id = Guid.NewGuid().ToString("N");
        try
        {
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
        catch
        {
            // Keep the blob reference count consistent if the attachment row cannot be created.
            blobs.Delete(hash);
            throw;
        }
        }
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
        lock (BlobStore.LifecycleLock)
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
}
