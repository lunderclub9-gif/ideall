using Ideal.Backup;
using Ideal.Data;
using Ideal.Security;
using Xunit;

namespace Ideal.Tests;

public sealed class Phase6SmokeTests
{
    [Fact]
    public void Incremental_blob_backup_dedupes_and_restores()
    {
        using var db = new TempDatabase();
        using var signer = Ed25519Signer.Create();
        var backupsDir = Path.Combine(db.Directory, "backups");
        var blobsDir = Path.Combine(db.Directory, "blobs");
        Directory.CreateDirectory(blobsDir);
        var blobs = new BlobStore(db.Factory, db.Directory, db.Key);
        var manager = new BackupManager(db.Factory, backupsDir, "srv", signer, blobsDir);

        // Store a 1 MB blob.
        var content = new byte[1024 * 1024];
        new Random(1).NextBytes(content);
        var hash = blobs.Store(content);

        // First backup should include the blob.
        var o1 = manager.Create(db.Key, "b1");
        Assert.True(o1.Verified);
        Assert.Contains(hash, o1.Manifest.IncludedBlobHashes);
        var size1 = new FileInfo(o1.File).Length;

        // Second backup (no changes) should include zero new blobs and be smaller.
        var o2 = manager.Create(db.Key, "b2");
        Assert.True(o2.Verified);
        Assert.Empty(o2.Manifest.IncludedBlobHashes);
        Assert.True(new FileInfo(o2.File).Length < size1, "incremental backup should be smaller");

        // Restore second backup into a fresh dir and verify blob present.
        var restoreDir = Path.Combine(db.Directory, "restore");
        Directory.CreateDirectory(restoreDir);
        var rFactory = new DatabaseFactory(Path.Combine(restoreDir, "data", "ideal.db"), db.Key);
        Directory.CreateDirectory(Path.Combine(restoreDir, "data"));
        var rManager = new BackupManager(rFactory, Path.Combine(restoreDir, "backups"), "srv", signer, Path.Combine(restoreDir, "blobs"));
        var restore = rManager.Restore(o2.File, db.Key, signer.ExportPublicKey());
        Assert.True(restore.Ok, restore.Error);
        var restoredBlobPath = Path.Combine(restoreDir, "blobs", hash[..2], hash);
        Assert.True(File.Exists(restoredBlobPath));
    }
}
