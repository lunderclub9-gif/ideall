using System.Text;
using Ideal.Data;
using Xunit;

namespace Ideal.Tests;

public sealed class EntityAttachmentTests
{
    [Fact]
    public void Entity_attachments_are_encrypted_scoped_and_persisted()
    {
        using var db = new TempDatabase();
        var employee = new EmployeeService(db.Factory).Create("Amina", "Kaci");
        var project = new ProjectService(db.Factory).Create("Projet documente");
        var blobs = new BlobStore(db.Factory, db.Directory, db.Key);
        var service = new EntityAttachmentService(db.Factory, blobs);
        var payload = Encoding.UTF8.GetBytes("contrat confidentiel");

        var first = service.Add("employee", employee.Id, "contrat.pdf", payload, "application/pdf");
        var second = service.Add("project", project.Id, "contrat-copie.pdf", payload, "application/pdf");

        Assert.Single(service.List("employee", employee.Id));
        Assert.Single(service.List("project", project.Id));
        Assert.Null(service.Download(first.Id, "project", project.Id));
        Assert.Equal(payload, service.Download(first.Id, "employee", employee.Id)!.Content);

        var encryptedPath = Path.Combine(blobs.BlobsDirectory, first.BlobHash[..2], first.BlobHash);
        Assert.True(File.Exists(encryptedPath));
        Assert.Equal("IDL2", Encoding.ASCII.GetString(File.ReadAllBytes(encryptedPath), 0, 4));
        Assert.Equal(payload, blobs.Read(first.BlobHash));

        var reopened = new EntityAttachmentService(new DatabaseFactory(db.DatabasePath, db.Key),
            new BlobStore(new DatabaseFactory(db.DatabasePath, db.Key), db.Directory, db.Key));
        Assert.Equal("contrat.pdf", reopened.List("employee", employee.Id).Single().Name);

        Assert.True(service.Delete(first.Id, "employee", employee.Id));
        Assert.Equal(payload, blobs.Read(second.BlobHash));
        Assert.Empty(blobs.FindOrphanedHashes());
        Assert.True(service.Delete(second.Id, "project", project.Id));
        Assert.Null(blobs.Read(second.BlobHash));
    }

    [Fact]
    public void Entity_attachments_reject_invalid_owner_and_archived_records()
    {
        using var db = new TempDatabase();
        var employee = new EmployeeService(db.Factory).Create("Karim", "Test");
        var blobs = new BlobStore(db.Factory, db.Directory, db.Key);
        var service = new EntityAttachmentService(db.Factory, blobs);

        Assert.Throws<ArgumentException>(() => service.Add("supplier", employee.Id, "x.txt", new byte[] { 1 }));
        Assert.Throws<KeyNotFoundException>(() => service.Add("employee", "missing", "x.txt", new byte[] { 1 }));
        Assert.True(new EmployeeService(db.Factory).Archive(employee.Id));
        Assert.Throws<KeyNotFoundException>(() => service.Add("employee", employee.Id, "x.txt", new byte[] { 1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => service.Add("employee", employee.Id, "large.bin", new byte[5 * 1024 * 1024 + 1]));
    }
}