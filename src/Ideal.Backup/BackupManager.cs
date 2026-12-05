using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ideal.Contracts;
using Ideal.Data;
using Ideal.Security;

namespace Ideal.Backup;

public sealed class BackupManifest
{
    public string FormatVersion { get; set; } = "1";
    public string AppVersion { get; set; } = "0.1.0";
    public string ServerId { get; set; } = "";
    public int SchemaVersion { get; set; }
    public int DocumentCount { get; set; }
    public int ChangeCount { get; set; }
    public long CreatedAtUtc { get; set; }
    public string SnapshotMethod { get; set; } = "";
    public string? MachineName { get; set; }
}

public sealed class BackupOutcome
{
    public string File { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long SizeBytes { get; set; }
    public BackupManifest Manifest { get; set; } = new();
    public bool Verified { get; set; }
}

public sealed class RestoreOutcome
{
    public bool Ok { get; set; }
    public BackupManifest? Manifest { get; set; }
    public int DocumentCount { get; set; }
    public int ChangeCount { get; set; }
    public string? SafetyCopyPath { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// Encrypted, signed, self-describing backup container (spec v2 §8.2):
///
///   "IDB1" | u32 manifestLength | manifest JSON | signature(64) | AES-GCM chunk stream
///
/// The Ed25519 signature covers the manifest bytes plus the ciphertext, so a
/// tampered backup is refused before any decryption or write takes place.
/// </summary>
public sealed class BackupManager(DatabaseFactory factory, string backupsDirectory, string serverId, Ed25519Signer signer)
{
    private static readonly byte[] Magic = "IDB1"u8.ToArray();

    public string BackupsDirectory { get; } = backupsDirectory;

    public BackupOutcome Create(byte[] dek, string? label = null)
    {
        Directory.CreateDirectory(BackupsDirectory);
        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
        var finalPath = Path.Combine(BackupsDirectory, $"ideal-{stamp}{(label is null ? "" : "-" + label)}.idealbackup");
        var tempDb = Path.Combine(Path.GetTempPath(), $"ideal-snapshot-{Guid.NewGuid():N}.db");

        try
        {
            var (docCount, changeCount, method) = SnapshotDatabase(tempDb, dek);
            var manifest = new BackupManifest
            {
                ServerId = serverId,
                SchemaVersion = Migrations.CurrentVersion,
                DocumentCount = docCount,
                ChangeCount = changeCount,
                CreatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                SnapshotMethod = method,
                MachineName = Environment.MachineName
            };

            var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, IpcFraming.JsonOptions);

            // Build signature over manifest + ciphertext in a second pass.
            var cipherTemp = Path.Combine(Path.GetTempPath(), $"ideal-cipher-{Guid.NewGuid():N}.bin");
            try
            {
                using (var src = File.OpenRead(tempDb))
                using (var dst = File.Create(cipherTemp))
                {
                    AesGcmStreamCipher.Encrypt(src, dst, dek);
                }

                // Sign the SHA-256 digest of (manifest || ciphertext), so signing and
                // verification both stream and never hold a multi-gigabyte backup in memory.
                byte[] signature;
                using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    hash.AppendData(manifestBytes);
                    using (var cipherStream = File.OpenRead(cipherTemp))
                    {
                        var buf = new byte[64 * 1024];
                        int n;
                        while ((n = cipherStream.Read(buf, 0, buf.Length)) > 0) hash.AppendData(buf, 0, n);
                    }
                    signature = signer.Sign(hash.GetHashAndReset());
                }

                using (var output = File.Create(finalPath))
                {
                    output.Write(Magic);
                    var len = BitConverter.GetBytes(manifestBytes.Length);
                    output.Write(len);
                    output.Write(manifestBytes);
                    output.Write(signature);
                    using var cipherStream = File.OpenRead(cipherTemp);
                    cipherStream.CopyTo(output);
                }
            }
            finally
            {
                TryDelete(cipherTemp);
            }

            var sha = ComputeSha256(finalPath);
            var verified = Verify(finalPath, signer.ExportPublicKey());

            return new BackupOutcome
            {
                File = finalPath,
                Sha256 = sha,
                SizeBytes = new FileInfo(finalPath).Length,
                Manifest = manifest,
                Verified = verified
            };
        }
        finally
        {
            TryDelete(tempDb);
        }
    }

    /// <summary>Signature + structure verification. Never touches the existing database.</summary>
    public static bool Verify(string backupFile, byte[] publicKey, out BackupManifest? manifest, out string? error)
    {
        manifest = null;
        error = null;

        try
        {
            using var stream = File.OpenRead(backupFile);
            Span<byte> magic = stackalloc byte[4];
            if (stream.Read(magic) != 4 || !magic.SequenceEqual(Magic))
            {
                error = "Format de sauvegarde non reconnu.";
                return false;
            }

            var lenBytes = new byte[4];
            if (stream.Read(lenBytes) != 4) { error = "En-tete tronque."; return false; }
            var manifestLength = BitConverter.ToInt32(lenBytes);
            if (manifestLength <= 0 || manifestLength > 1024 * 1024) { error = "En-tete invalide."; return false; }

            var manifestBytes = new byte[manifestLength];
            stream.ReadExactly(manifestBytes);
            manifest = JsonSerializer.Deserialize<BackupManifest>(manifestBytes, IpcFraming.JsonOptions);

            var signature = new byte[64];
            stream.ReadExactly(signature);

            // Streaming digest of manifest + ciphertext; the signature covers this digest.
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(manifestBytes);
            var buffer = new byte[64 * 1024];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                hash.AppendData(buffer, 0, read);
            var digest = hash.GetHashAndReset();

            if (!Ed25519Signer.Verify(publicKey, digest, signature))
            {
                error = "Signature de sauvegarde invalide.";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool Verify(string backupFile, byte[] publicKey) => Verify(backupFile, publicKey, out _, out _);

    /// <summary>
    /// Restores into the live data directory with a safety copy of the current state.
    /// Refuses to proceed unless the signature verifies (spec v2 §8.6).
    /// </summary>
    public RestoreOutcome Restore(string backupFile, byte[] dek, byte[] publicKey)
    {
        if (!Verify(backupFile, publicKey, out var manifest, out var error))
            return new RestoreOutcome { Ok = false, Error = error ?? "Sauvegarde invalide." };

        var staged = Path.Combine(Path.GetTempPath(), $"ideal-restore-{Guid.NewGuid():N}.db");
        try
        {
            try
            {
                using var input = File.OpenRead(backupFile);
                input.Seek(4 + 4 + BitConverter.ToInt32(ReadHeaderLength(backupFile)) + 64, SeekOrigin.Begin);
                using var output = File.Create(staged);
                AesGcmStreamCipher.Decrypt(input, output, dek);
            }
            catch (CryptographicException)
            {
                // Wrong key or tampered ciphertext: a clean refusal, never a partial restore.
                return new RestoreOutcome { Ok = false, Error = "Cle incorrecte ou sauvegarde alteree." };
            }

            // Prove the decrypted snapshot is a readable SQLCipher database before replacing anything.
            var stagedFactory = new DatabaseFactory(staged, dek);
            if (!stagedFactory.CanOpenWithKey())
                return new RestoreOutcome { Ok = false, Error = "Instantane illisible apres dechiffrement." };

            int docCount, changeCount;
            using (var c = stagedFactory.Open())
            {
                docCount = Count(c, "document");
                changeCount = Count(c, "change_log");
            }

            // Safety copy of the current database.
            string? safety = null;
            if (File.Exists(factory.DatabasePath))
            {
                safety = factory.DatabasePath + $".before-restore-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}";
                File.Copy(factory.DatabasePath, safety, overwrite: true);
            }

            File.Copy(staged, factory.DatabasePath, overwrite: true);
            foreach (var sidecar in new[] { "-wal", "-shm" })
                TryDelete(factory.DatabasePath + sidecar);

            // Reopen through the real factory to confirm the restored DB is usable.
            if (!factory.CanOpenWithKey())
                return new RestoreOutcome { Ok = false, Error = "Base restauree illisible.", SafetyCopyPath = safety };

            return new RestoreOutcome
            {
                Ok = true,
                Manifest = manifest,
                DocumentCount = docCount,
                ChangeCount = changeCount,
                SafetyCopyPath = safety
            };
        }
        finally
        {
            TryDelete(staged);
        }
    }

    private (int Documents, int Changes, string Method) SnapshotDatabase(string destination, byte[] dek)
    {
        try
        {
            using (var c = factory.Open())
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "VACUUM INTO $path;";
                cmd.Parameters.AddWithValue("$path", destination);
                cmd.ExecuteNonQuery();
            }

            var probe = new DatabaseFactory(destination, dek);
            if (!probe.CanOpenWithKey()) throw new InvalidOperationException("VACUUM INTO produced an unreadable snapshot.");

            using var conn = probe.Open();
            return (Count(conn, "document"), Count(conn, "change_log"), "vacuum-into");
        }
        catch (Exception)
        {
            // Fallback: single-writer architecture allows a checkpointed file copy under a write lock.
            TryDelete(destination);
            using var c = factory.Open();
            using (var cp = c.CreateCommand())
            {
                cp.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                cp.ExecuteNonQuery();
            }
            File.Copy(factory.DatabasePath, destination, overwrite: true);

            var probe = new DatabaseFactory(destination, dek);
            using var conn = probe.Open();
            return (Count(conn, "document"), Count(conn, "change_log"), "checkpoint-copy");
        }
    }

    private static byte[] ReadHeaderLength(string file)
    {
        using var s = File.OpenRead(file);
        s.Seek(4, SeekOrigin.Begin);
        var b = new byte[4];
        s.ReadExactly(b);
        return b;
    }

    private static int Count(Microsoft.Data.Sqlite.SqliteConnection c, string table)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT count(*) FROM {table};";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public static string ComputeSha256(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    /// <summary>Deletes backups beyond the retention count (spec v2 §8.1).</summary>
    public int ApplyRetention(int keep)
    {
        if (!Directory.Exists(BackupsDirectory)) return 0;
        var files = Directory.GetFiles(BackupsDirectory, "*.idealbackup")
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.CreationTimeUtc)
            .ToList();

        var removed = 0;
        foreach (var f in files.Skip(keep))
        {
            try { f.Delete(); removed++; } catch (IOException) { /* in use: next run */ }
        }
        return removed;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }
}
