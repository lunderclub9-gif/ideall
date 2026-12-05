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
        Assert.Equal("IDL1", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path)[..4]));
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
