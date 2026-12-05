using Ideal.Data;
using Xunit;

namespace Ideal.Tests;

public sealed class ClientsSuppliersTests
{
    [Fact]
    public void Client_crud_and_soft_delete_are_persistent()
    {
        using var db = new TempDatabase();
        var service = new ClientService(db.Factory);
        var created = service.Create("  Société Alpha  ", "a@example.test", "0102030405", "Rue A", "note");
        Assert.Equal("Société Alpha", created.Name);
        Assert.Single(service.List());
        var updated = service.Update(created.Id, "Société Beta", phone: "0600000000");
        Assert.NotNull(updated);
        Assert.Equal("Société Beta", updated!.Name);
        Assert.True(service.SoftDelete(created.Id));
        Assert.Empty(service.List());
        Assert.Single(service.List(includeDeleted: true));
    }

    [Fact]
    public void Supplier_crud_and_restart_preserve_data()
    {
        using var db = new TempDatabase();
        var service = new SupplierService(db.Factory);
        var created = service.Create("Fournisseur Delta", email: "d@example.test");
        Assert.Equal(created.Id, service.List().Single().Id);
        var reopened = new DatabaseFactory(db.DatabasePath, db.Key);
        var afterRestart = new SupplierService(reopened);
        Assert.Equal("Fournisseur Delta", afterRestart.List().Single().Name);
        Assert.True(service.SoftDelete(created.Id));
        Assert.False(service.SoftDelete(created.Id));
    }

    [Fact]
    public void Client_and_supplier_require_a_non_blank_name()
    {
        using var db = new TempDatabase();
        Assert.Throws<ArgumentException>(() => new ClientService(db.Factory).Create("  "));
        Assert.Throws<ArgumentException>(() => new SupplierService(db.Factory).Create(""));
    }
}
