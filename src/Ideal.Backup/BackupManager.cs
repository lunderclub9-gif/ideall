using System.IO.Compression;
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
    // Phase 6: incremental blob chain.
    public string? ParentBackup { get; set; }
    public List<string> BlobHashes { get; set; } = new();
    public List<string> IncludedBlobHashes { get; set; } = new();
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
/// Encrypted, signed backup container.
///
/// New (Phase 6) format "IDB2": Zip64 payload (database snapshot + incremental blobs)
/// wrapped in the same signed AES-GCM envelope as IDB1.
///
/// Legacy "IDB1" format (database snapshot only, no blobs) is still readable so older
/// backups remain restorable.
/// </summary>
public sealed class BackupManager : IDisposable
{
    private static readonly byte[] MagicV1 = "IDB1"u8.ToArray();
    private static readonly byte[] MagicV2 = "IDB2"u8.ToArray();

    private readonly DatabaseFactory _factory;
    private readonly Ed25519Signer _signer;
    private readonly string? _blobsDirectory;

    public string BackupsDirectory { get; }

    public BackupManager(DatabaseFactory factory, string backupsDirectory, string serverId, Ed25519Signer signer, string? blobsDirectory = null)
    {
        _factory = factory;
        BackupsDirectory = backupsDirectory;
        ServerId = serverId;
        _signer = signer;
        _blobsDirectory = blobsDirectory;
    }

    public string ServerId { get; }

    public BackupOutcome Create(byte[] dek, string? label = null)
    {
        Directory.CreateDirectory(BackupsDirectory);
        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
        var finalPath = Path.Combine(BackupsDirectory, $"ideal-{stamp}{(label is null ? "" : "-" + label)}.idealbackup");
        var tempDb = Path.Combine(Path.GetTempPath(), $"ideal-snapshot-{Guid.NewGuid():N}.db");
        var stageDir = Path.Combine(Path.GetTempPath(), $"ideal-stage-{Guid.NewGuid():N}");
        var zipPath = Path.Combine(Path.GetTempPath(), $"ideal-zip-{Guid.NewGuid():N}.zip");

        try
        {
            var (docCount, changeCount, method) = SnapshotDatabase(tempDb, dek);

            // Collect the set of blobs referenced by the live database.
            var currentBlobs = ReadBlobHashes(_factory);

            // Parent = most recent prior backup in the same directory.
            var parent = FindLatestBackup(BackupsDirectory, finalPath);
            var parentManifest = parent is null ? null : ReadManifestUnsafe(parent);
            var parentBlobs = new HashSet<string>(parentManifest?.BlobHashes ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var newBlobs = currentBlobs.Where(h => !parentBlobs.Contains(h)).ToList();

            var manifest = new BackupManifest
            {
                ServerId = ServerId,
                SchemaVersion = Migrations.CurrentVersion,
                DocumentCount = docCount,
                ChangeCount = changeCount,
                CreatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                SnapshotMethod = method,
                MachineName = Environment.MachineName,
                ParentBackup = parent is null ? null : Path.GetFileName(parent),
                BlobHashes = currentBlobs,
                IncludedBlobHashes = newBlobs
            };

            var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, IpcFraming.JsonOptions);

            Directory.CreateDirectory(stageDir);
            var dbStage = Path.Combine(stageDir, "database.sqlcipher");
            File.Copy(tempDb, dbStage, overwrite: true);

            // Stage only the blobs that are new since the parent snapshot.
            foreach (var hash in newBlobs)
            {
                var src = BlobPath(hash);
                if (src is null || !File.Exists(src)) continue;
                var dstDir = Path.Combine(stageDir, "blobs", hash[..2]);
                Directory.CreateDirectory(dstDir);
                File.Copy(src, Path.Combine(dstDir, hash), overwrite: true);
            }

            // Zip the stage directory.
            if (File.Exists(zipPath)) File.Delete(zipPath);
            ZipFile.CreateFromDirectory(stageDir, zipPath, CompressionLevel.Optimal, includeBaseDirectory: false);

            var cipherTemp = Path.Combine(Path.GetTempPath(), $"ideal-cipher-{Guid.NewGuid():N}.bin");
            try
            {
                using (var src = File.OpenRead(zipPath))
                using (var dst = File.Create(cipherTemp))
                {
                    AesGcmStreamCipher.Encrypt(src, dst, dek);
                }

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
                    signature = _signer.Sign(hash.GetHashAndReset());
                }

                using (var output = File.Create(finalPath))
                {
                    output.Write(MagicV2);
                    output.Write(BitConverter.GetBytes(manifestBytes.Length));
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
            var verified = Verify(finalPath, _signer.ExportPublicKey());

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
            TryDelete(zipPath);
            TryDeleteDirectory(stageDir);
        }
    }

    public static bool Verify(string backupFile, byte[] publicKey) => Verify(backupFile, publicKey, out _, out _);

    public static bool Verify(string backupFile, byte[] publicKey, out BackupManifest? manifest, out string? error)
    {
        manifest = null;
        error = null;

        try
        {
            using var stream = File.OpenRead(backupFile);
            Span<byte> magic = stackalloc byte[4];
            if (stream.Read(magic) != 4) { error = "En-tete tronque."; return false; }

            bool v2 = magic.SequenceEqual(MagicV2);
            bool v1 = magic.SequenceEqual(MagicV1);
            if (!v2 && !v1) { error = "Format de sauvegarde non reconnu."; return false; }

            var lenBytes = new byte[4];
            if (stream.Read(lenBytes) != 4) { error = "En-tete tronque."; return false; }
            var manifestLength = BitConverter.ToInt32(lenBytes);
            if (manifestLength <= 0 || manifestLength > 1024 * 1024) { error = "En-tete invalide."; return false; }

            var manifestBytes = new byte[manifestLength];
            stream.ReadExactly(manifestBytes);
            manifest = JsonSerializer.Deserialize<BackupManifest>(manifestBytes, IpcFraming.JsonOptions);

            var signature = new byte[64];
            stream.ReadExactly(signature);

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

    public RestoreOutcome Restore(string backupFile, byte[] dek, byte[] publicKey)
    {
        if (!Verify(backupFile, publicKey, out var manifest, out var error))
            return new RestoreOutcome { Ok = false, Error = error ?? "Sauvegarde invalide." };

        var isV2 = IsV2(backupFile);

        var stagedDb = Path.Combine(Path.GetTempPath(), $"ideal-restore-{Guid.NewGuid():N}.db");
        var tempDir = Path.Combine(Path.GetTempPath(), $"ideal-restore-{Guid.NewGuid():N}");
        try
        {
            if (isV2)
            {
                // Decrypt to temp zip, extract.
                var zipPath = Path.Combine(Path.GetTempPath(), $"ideal-restore-zip-{Guid.NewGuid():N}.zip");
                try
                {
                    using (var input = File.OpenRead(backupFile))
                    {
                        SeekPastHeader(input, backupFile);
                        using var output = File.Create(zipPath);
                        AesGcmStreamCipher.Decrypt(input, output, dek);
                    }

                    Directory.CreateDirectory(tempDir);
                    ZipFile.ExtractToDirectory(zipPath, tempDir, overwriteFiles: true);
                }
                finally
                {
                    TryDelete(zipPath);
                }
            }
            else
            {
                // Legacy IDB1: ciphertext is the database directly.
                Directory.CreateDirectory(tempDir);
                using (var input = File.OpenRead(backupFile))
                {
                    SeekPastHeader(input, backupFile);
                    using var output = File.Create(stagedDb);
                    AesGcmStreamCipher.Decrypt(input, output, dek);
                }
            }

            if (isV2)
            {
                var extractedDb = Path.Combine(tempDir, "database.sqlcipher");
                if (!File.Exists(extractedDb))
                    return new RestoreOutcome { Ok = false, Error = "Instantane manquant dans la sauvegarde." };
                File.Copy(extractedDb, stagedDb, overwrite: true);
            }

            var stagedFactory = new DatabaseFactory(stagedDb, dek);
            if (!stagedFactory.CanOpenWithKey())
                return new RestoreOutcome { Ok = false, Error = "Instantane illisible apres dechiffrement." };

            int docCount, changeCount;
            using (var c = stagedFactory.Open())
            {
                docCount = Count(c, "document");
                changeCount = Count(c, "change_log");
            }

            // Restore blobs from this backup and its ancestors.
            RestoreBlobs(backupFile, tempDir, dek, publicKey, _factory);

            // Safety copy of current database.
            string? safety = null;
            if (File.Exists(_factory.DatabasePath))
            {
                safety = _factory.DatabasePath + $".before-restore-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}";
                File.Copy(_factory.DatabasePath, safety, overwrite: true);
            }

            File.Copy(stagedDb, _factory.DatabasePath, overwrite: true);
            foreach (var sidecar in new[] { "-wal", "-shm" })
                TryDelete(_factory.DatabasePath + sidecar);

            if (!_factory.CanOpenWithKey())
                return new RestoreOutcome { Ok = false, Error = "Base restauree illisible.", SafetyCopyPath = safety, Manifest = manifest };

            return new RestoreOutcome
            {
                Ok = true,
                Manifest = manifest,
                DocumentCount = docCount,
                ChangeCount = changeCount,
                SafetyCopyPath = safety
            };
        }
        catch (CryptographicException)
        {
            return new RestoreOutcome { Ok = false, Error = "Cle incorrecte ou sauvegarde alteree." };
        }
        finally
        {
            TryDelete(stagedDb);
            TryDeleteDirectory(tempDir);
        }
    }

    private void RestoreBlobs(string backupFile, string currentTempDir, byte[] dek, byte[] publicKey, DatabaseFactory factory)
    {
        var blobsDir = BlobsDirectoryFor(factory) ?? Path.Combine(Path.GetTempPath(), "blobs");
        Directory.CreateDirectory(blobsDir);

        // Collect included blobs from this backup.
        CopyBlobsFromDir(Path.Combine(currentTempDir, "blobs"), blobsDir);

        // Walk parent chain.
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var currentFile = backupFile;
        while (true)
        {
            if (!visited.Add(currentFile)) break;
            if (!Verify(currentFile, publicKey, out var m, out _)) break;
            if (string.IsNullOrWhiteSpace(m?.ParentBackup)) break;
            var parentPath = Path.Combine(Path.GetDirectoryName(currentFile)!, m.ParentBackup!);
            if (!File.Exists(parentPath)) break;

            // Decrypt+extract parent to temp and copy its blobs.
            var parentTemp = Path.Combine(Path.GetTempPath(), $"ideal-parent-{Guid.NewGuid():N}");
            Directory.CreateDirectory(parentTemp);
            var parentZip = Path.Combine(Path.GetTempPath(), $"ideal-parent-zip-{Guid.NewGuid():N}.zip");
            try
            {
                using (var input = File.OpenRead(parentPath))
                {
                    SeekPastHeader(input, parentPath);
                    using var output = File.Create(parentZip);
                    AesGcmStreamCipher.Decrypt(input, output, dek);
                }
                ZipFile.ExtractToDirectory(parentZip, parentTemp, overwriteFiles: true);
                CopyBlobsFromDir(Path.Combine(parentTemp, "blobs"), blobsDir);
            }
            catch { /* best effort */ }
            finally
            {
                TryDelete(parentZip);
                TryDeleteDirectory(parentTemp);
            }

            currentFile = parentPath;
        }
    }

    private static void CopyBlobsFromDir(string srcBlobsDir, string dstBlobsDir)
    {
        if (!Directory.Exists(srcBlobsDir)) return;
        foreach (var file in Directory.GetFiles(srcBlobsDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(srcBlobsDir, file);
            var dst = Path.Combine(dstBlobsDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            if (!File.Exists(dst)) File.Copy(file, dst, overwrite: false);
        }
    }

    private static string? BlobsDirectoryFor(DatabaseFactory factory)
    {
        var dataDir = Path.GetDirectoryName(Path.GetDirectoryName(factory.DatabasePath));
        return dataDir is null ? null : Path.Combine(dataDir, "blobs");
    }

    private string? BlobPath(string hash)
    {
        var dir = _blobsDirectory ?? BlobsDirectoryFor(_factory);
        if (dir is null) return null;
        return Path.Combine(dir, hash[..2], hash);
    }

    private static List<string> ReadBlobHashes(DatabaseFactory factory)
    {
        var list = new List<string>();
        try
        {
            using var c = factory.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT hash FROM blob;";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(0));
        }
        catch { /* table may not exist in older schemas */ }
        return list;
    }

    private static string? FindLatestBackup(string dir, string excludePath)
    {
        if (!Directory.Exists(dir)) return null;
        return Directory.GetFiles(dir, "*.idealbackup")
            .Where(p => !string.Equals(p, excludePath, StringComparison.OrdinalIgnoreCase))
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.CreationTimeUtc)
            .FirstOrDefault()?.FullName;
    }

    // Fix TryReadManifest: signature can't be verified with empty key. Re-implement header parse without signature.
    public static BackupManifest? ReadManifestUnsafe(string backupFile)
    {
        try
        {
            using var s = File.OpenRead(backupFile);
            Span<byte> magic = stackalloc byte[4];
            if (s.Read(magic) != 4) return null;
            if (!magic.SequenceEqual(MagicV1) && !magic.SequenceEqual(MagicV2)) return null;
            var lenBytes = new byte[4];
            if (s.Read(lenBytes) != 4) return null;
            var len = BitConverter.ToInt32(lenBytes);
            if (len <= 0 || len > 1024 * 1024) return null;
            var bytes = new byte[len];
            s.ReadExactly(bytes);
            return JsonSerializer.Deserialize<BackupManifest>(bytes, IpcFraming.JsonOptions);
        }
        catch { return null; }
    }

    private static bool IsV2(string backupFile)
    {
        try
        {
            using var s = File.OpenRead(backupFile);
            Span<byte> magic = stackalloc byte[4];
            if (s.Read(magic) != 4) return false;
            return magic.SequenceEqual(MagicV2);
        }
        catch { return false; }
    }

    private static void SeekPastHeader(FileStream input, string file)
    {
        // magic(4) + len(4) + manifest(len) + signature(64)
        input.Seek(0, SeekOrigin.Begin);
        input.Seek(4 + 4, SeekOrigin.Begin);
        var lenBytes = new byte[4];
        // re-read manifest length from offset 4
        input.Seek(4, SeekOrigin.Begin);
        input.ReadExactly(lenBytes);
        var len = BitConverter.ToInt32(lenBytes);
        input.Seek(4 + 4 + len + 64, SeekOrigin.Begin);
    }

    private (int Documents, int Changes, string Method) SnapshotDatabase(string destination, byte[] dek)
    {
        try
        {
            using (var c = _factory.Open())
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
            TryDelete(destination);
            using var c = _factory.Open();
            using (var cp = c.CreateCommand())
            {
                cp.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                cp.ExecuteNonQuery();
            }
            File.Copy(_factory.DatabasePath, destination, overwrite: true);

            var probe = new DatabaseFactory(destination, dek);
            using var conn = probe.Open();
            return (Count(conn, "document"), Count(conn, "change_log"), "checkpoint-copy");
        }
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
            try { f.Delete(); removed++; } catch (IOException) { }
        }
        return removed;
    }

    /// <summary>Deletes backups older than the given age (30-day retention, spec v2 §8.1).</summary>
    public int ApplyRetention(TimeSpan maxAge)
    {
        if (!Directory.Exists(BackupsDirectory)) return 0;
        var cutoff = DateTime.UtcNow - maxAge;
        var removed = 0;
        foreach (var path in Directory.GetFiles(BackupsDirectory, "*.idealbackup"))
        {
            try
            {
                var fi = new FileInfo(path);
                if (fi.CreationTimeUtc < cutoff) { fi.Delete(); removed++; }
            }
            catch (IOException) { }
        }
        return removed;
    }

    /// <summary>Restore verification into a temp folder (counts + blob hashes).</summary>
    public RestoreOutcome VerifyRestore(string backupFile, byte[] dek, byte[] publicKey)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"ideal-verify-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var tempDb = Path.Combine(tempDir, "data", "ideal.db");
            Directory.CreateDirectory(Path.GetDirectoryName(tempDb)!);
            var factory = new DatabaseFactory(tempDb, dek);
            var blobs = BlobsDirectoryFor(factory) ?? Path.Combine(tempDir, "blobs");
            var manager = new BackupManager(factory, Path.Combine(tempDir, "backups"), ServerId, _signer, blobs);
            var result = manager.Restore(backupFile, dek, publicKey);
            if (!result.Ok) return result;

            // Verify blob hashes exist on disk.
            if (result.Manifest is not null)
            {
                foreach (var h in result.Manifest.BlobHashes)
                {
                    var bd = BlobsDirectoryFor(factory) ?? Path.Combine(tempDir, "blobs");
                    var p = Path.Combine(bd, h[..2], h);
                    if (!File.Exists(p))
                    {
                        return new RestoreOutcome { Ok = false, Error = "Blob manquant apres restauration.", Manifest = result.Manifest };
                    }
                }
            }
            return result;
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    // External drive helpers (spec v2 §8.4).
    public static IEnumerable<string> FindExternalTargets()
    {
        var results = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var configured = Environment.GetEnvironmentVariable("IDEAL_BACKUP_EXTERNAL_PATH");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var full = Path.GetFullPath(configured);
            if (Directory.Exists(full)) results.Add(full);
        }
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.DriveType is not (DriveType.Removable or DriveType.Fixed)) continue;
                var root = drive.RootDirectory.FullName;
                var candidate = Path.Combine(root, "IDEAL-Backups");
                // Automatically use every removable USB drive. Fixed external disks require
                // an explicit .ideal-target marker or an existing IDEAL-Backups directory.
                if (drive.DriveType == DriveType.Removable || Directory.Exists(candidate) || File.Exists(Path.Combine(root, ".ideal-target")))
                    results.Add(candidate);
            }
            catch { }
        }
        return results;
    }

    public string CopyToExternal(string backupFile, string targetDir)
    {
        if (!File.Exists(backupFile)) throw new FileNotFoundException("Backup file not found.", backupFile);
        Directory.CreateDirectory(targetDir);
        var dst = Path.Combine(targetDir, Path.GetFileName(backupFile));
        var expected = ComputeSha256(backupFile);
        File.Copy(backupFile, dst, overwrite: true);
        if (!string.Equals(expected, ComputeSha256(dst), StringComparison.OrdinalIgnoreCase))
        {
            TryDelete(dst);
            throw new IOException("External backup verification failed.");
        }
        return dst;
    }

    public static int ApplyRetentionInDirectory(string directory, TimeSpan maxAge)
    {
        if (!Directory.Exists(directory)) return 0;
        var cutoff = DateTime.UtcNow - maxAge;
        var removed = 0;
        foreach (var path in Directory.GetFiles(directory, "*.idealbackup"))
        {
            try { if (File.GetCreationTimeUtc(path) < cutoff) { File.Delete(path); removed++; } }
            catch (IOException) { }
        }
        return removed;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch (IOException) { }
    }

    public void Dispose() { }
}
