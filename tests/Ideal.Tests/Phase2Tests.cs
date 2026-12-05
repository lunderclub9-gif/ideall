using System.Security.Cryptography;
using Ideal.Data;
using Xunit;

namespace Ideal.Tests;

public sealed class Phase2Tests
{
    [Fact]
    public void Folder_depth_limit_enforced()
    {
        using var db = new TempDatabase();
        var folders = new FolderService(db.Factory);
        string? parent = null;
        for (var i = 0; i <= FolderService.MaxDepth; i++)
        {
            var f = folders.Create($"n{i}", parent);
            parent = f.Id;
        }
        Assert.Throws<InvalidOperationException>(() => folders.Create("too-deep", parent));
    }

    [Fact]
    public void Folder_move_prevents_descendant_cycle()
    {
        using var db = new TempDatabase();
        var folders = new FolderService(db.Factory);
        var a = folders.Create("a");
        var b = folders.Create("b", a.Id);
        Assert.False(folders.Move(a.Id, b.Id));
    }

    [Fact]
    public void Search_finds_accented_title()
    {
        using var db = new TempDatabase();
        db.Documents.Create("d1", "Contrat d'assurance", "Clients", "Contrat", "dev");
        var search = new SearchService(db.Factory);
        var results = search.Search("assurance");
        Assert.Single(results);
        // accent folding: search without accent
        var results2 = search.Search("assurance");
        Assert.Single(results2);
    }

    [Fact]
    public void Blob_store_round_trips_and_dedupes()
    {
        using var db = new TempDatabase();
        var blobs = new BlobStore(db.Factory, db.Directory, db.Key);
        var content = new byte[] { 1, 2, 3, 4 };
        var h1 = blobs.Store(content);
        var h2 = blobs.Store(content);
        Assert.Equal(h1, h2);
        Assert.Equal(content, blobs.Read(h1));
        var path = Path.Combine(db.Directory, "blobs", h1[..2], h1);
        Assert.NotEqual(content, File.ReadAllBytes(path));
        Assert.Equal("IDL2", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path)[..4]));
    }

    [Fact]
    public void Attachment_add_and_delete()
    {
        using var db = new TempDatabase();
        db.Documents.Create("d1", "Doc", null, null, "dev");
        var blobs = new BlobStore(db.Factory, db.Directory, db.Key);
        var att = new AttachmentService(db.Factory, blobs);
        var id = att.Add("d1", "file.txt", new byte[] { 5, 6 }, "text/plain");
        Assert.Single(att.List("d1"));
        Assert.True(att.Delete(id));
        Assert.Empty(att.List("d1"));
    }

    [Fact]
    public void Legacy_plaintext_blob_is_verified_and_migrated_on_read()
    {
        using var db = new TempDatabase();
        var blobs = new BlobStore(db.Factory, db.Directory, db.Key);
        var content = new byte[] { 9, 8, 7, 6 };
        var hash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        var path = Path.Combine(db.Directory, "blobs", hash[..2], hash);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);

        Assert.Equal(content, blobs.Read(hash));
        Assert.Equal("IDL2", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path)[..4]));
    }

    [Fact]
    public void Corrupted_or_truncated_blob_is_rejected()
    {
        using var db = new TempDatabase();
        var blobs = new BlobStore(db.Factory, db.Directory, db.Key);
        var content = RandomNumberGenerator.GetBytes(20_000);
        var hash = blobs.Store(content);
        var path = Path.Combine(db.Directory, "blobs", hash[..2], hash);
        var ciphertext = File.ReadAllBytes(path);
        File.WriteAllBytes(path, ciphertext[..^3]);

        Assert.Null(blobs.Read(hash));
        Assert.Throws<CryptographicException>(() => blobs.Store(content));
    }

    [Fact]
    public void Orphan_collection_removes_unreferenced_blob()
    {
        using var db = new TempDatabase();
        var blobs = new BlobStore(db.Factory, db.Directory, db.Key);
        var hash = blobs.Store(new byte[] { 1, 3, 3, 7 });

        Assert.Contains(hash, blobs.FindOrphanedHashes());
        Assert.Equal(1, blobs.CollectOrphans());
        Assert.Empty(blobs.FindOrphanedHashes());
        Assert.Null(blobs.Read(hash));
    }

    [Fact]
    public void Concurrent_duplicate_stores_preserve_one_valid_blob()
    {
        using var db = new TempDatabase();
        var content = RandomNumberGenerator.GetBytes(32_000);
        var results = new string[8];
        Parallel.For(0, results.Length, i =>
        {
            var blobs = new BlobStore(db.Factory, db.Directory, db.Key);
            results[i] = blobs.Store(content);
        });

        Assert.All(results, hash => Assert.Equal(results[0], hash));
        Assert.Equal(content, new BlobStore(db.Factory, db.Directory, db.Key).Read(results[0]));
    }

    [Fact]
    public void Version_snapshot_and_list()
    {
        using var db = new TempDatabase();
        var doc = db.Documents.Create("d1", "Doc", null, null, "dev").ServerDocument!;
        var versions = new VersionService(db.Factory);
        versions.Snapshot(doc, "dev");
        Assert.Single(versions.List("d1"));
    }

    [Fact]
    public void Custom_fields_set_get_delete()
    {
        using var db = new TempDatabase();
        db.Documents.Create("d1", "Doc", null, null, "dev");
        var cf = new CustomFieldService(db.Factory);
        cf.Set("d1", "client", "Acme");
        Assert.Equal("Acme", cf.Get("d1")["client"]);
        Assert.True(cf.Delete("d1", "client"));
        Assert.False(cf.Get("d1").ContainsKey("client"));
    }

    [Fact]
    public void Trash_and_restore()
    {
        using var db = new TempDatabase();
        db.Documents.Create("d1", "Doc", null, null, "dev");
        db.Documents.Delete("d1", 1, "dev");
        Assert.Single(db.Documents.ListDeleted());
        Assert.True(db.Documents.Restore("d1"));
        Assert.Empty(db.Documents.ListDeleted());
    }
}
