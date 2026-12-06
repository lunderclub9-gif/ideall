using System.Text;
using Ideal.Backup;
using Ideal.Security;
using Xunit;

namespace Ideal.Tests;

public sealed class BackupTests
{
    [Fact]
    public void Backup_is_encrypted_signed_verified_and_restorable()
    {
        using var db = new TempDatabase();
        using var signer = Ed25519Signer.Create();
        var backupsDir = Path.Combine(db.Directory, "backups");
        var manager = new BackupManager(db.Factory, backupsDir, "server-test", signer);

        for (var i = 0; i < 25; i++)
            db.Documents.Create($"doc-{i}", $"Document {i}", "Dossier", "Type", "device-a");

        var outcome = manager.Create(db.Key, "test");

        Assert.True(File.Exists(outcome.File));
        Assert.True(outcome.Verified);
        Assert.Equal(25, outcome.Manifest.DocumentCount);
        Assert.True(outcome.Manifest.ChangeCount > 0, "change log must be captured in the backup");
        Assert.True(outcome.SizeBytes > 0);

        // The container must not leak document titles.
        var raw = Encoding.UTF8.GetString(File.ReadAllBytes(outcome.File));
        Assert.DoesNotContain("Document 1", raw);

        // Mutate the live database, then restore and confirm the earlier state comes back.
        db.Documents.Create("doc-after", "Ajouté après la sauvegarde", null, null, "device-a");
        Assert.Equal(26, db.Documents.Count());

        var restore = manager.Restore(outcome.File, db.Key, signer.ExportPublicKey());

        Assert.True(restore.Ok, restore.Error);
        Assert.Equal(25, restore.DocumentCount);
        Assert.NotNull(restore.SafetyCopyPath);
        Assert.True(File.Exists(restore.SafetyCopyPath));

        var documents = new Ideal.Data.DocumentService(db.Factory);
        Assert.Equal(25, documents.Count());
        Assert.Null(documents.Get("doc-after"));
    }

    [Fact]
    public void Tampered_backup_is_refused_before_restore()
    {
        using var db = new TempDatabase();
        using var signer = Ed25519Signer.Create();
        var manager = new BackupManager(db.Factory, Path.Combine(db.Directory, "backups"), "server-test", signer);

        db.Documents.Create("doc-1", "Document", null, null, "device-a");
        var outcome = manager.Create(db.Key, "test");

        var bytes = File.ReadAllBytes(outcome.File);
        bytes[^40] ^= 0xFF;
        File.WriteAllBytes(outcome.File, bytes);

        Assert.False(BackupManager.Verify(outcome.File, signer.ExportPublicKey(), out _, out var error));
        Assert.NotNull(error);

        var restore = manager.Restore(outcome.File, db.Key, signer.ExportPublicKey());
        Assert.False(restore.Ok);
    }

    [Fact]
    public void Wrong_key_cannot_restore_even_with_valid_signature()
    {
        using var db = new TempDatabase();
        using var signer = Ed25519Signer.Create();
        var manager = new BackupManager(db.Factory, Path.Combine(db.Directory, "backups"), "server-test", signer);

        db.Documents.Create("doc-1", "Document", null, null, "device-a");
        var outcome = manager.Create(db.Key, "test");

        var otherKey = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        var restore = manager.Restore(outcome.File, otherKey, signer.ExportPublicKey());

        Assert.False(restore.Ok);
    }

    [Fact]
    public void Retention_keeps_only_the_configured_number_of_backups()
    {
        using var db = new TempDatabase();
        using var signer = Ed25519Signer.Create();
        var dir = Path.Combine(db.Directory, "backups");
        var manager = new BackupManager(db.Factory, dir, "server-test", signer);

        db.Documents.Create("doc-1", "Document", null, null, "device-a");
        for (var i = 0; i < 4; i++)
        {
            manager.Create(db.Key, $"test{i}");
            Thread.Sleep(1100); // distinct timestamps in file names
        }

        var removed = manager.ApplyRetention(2);

        Assert.Equal(2, removed);
        Assert.Equal(2, Directory.GetFiles(dir, "*.idealbackup").Length);
    }
}


public sealed class ExternalBackupTests
{
    [Fact]
    public void External_copy_is_verified_and_external_retention_is_applied()
    {
        using var db=new TempDatabase();
        using var signer=Ed25519Signer.Create();
        var source=Path.Combine(db.Directory,"backups");
        var external=Path.Combine(db.Directory,"usb","IDEAL-Backups");
        var manager=new BackupManager(db.Factory,source,"server-test",signer);
        db.Documents.Create("doc-usb","Document USB",null,null,"device-a");
        var backup=manager.Create(db.Key,"usb");
        var copied=manager.CopyToExternal(backup.File,external);
        Assert.True(File.Exists(copied));
        Assert.Equal(BackupManager.ComputeSha256(backup.File),BackupManager.ComputeSha256(copied));
        var old=Path.Combine(external,"old.idealbackup");
        File.WriteAllText(old,"old");
        File.SetCreationTimeUtc(old,DateTime.UtcNow.AddDays(-40));
        Assert.Equal(1,BackupManager.ApplyRetentionInDirectory(external,TimeSpan.FromDays(30)));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(copied));
    }
}
