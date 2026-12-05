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


public sealed class ContractsTests
{
    [Fact]
    public void Contract_crud_numbering_relations_and_persistence()
    {
        using var db=new TempDatabase();
        var clients=new ClientService(db.Factory);
        var client=clients.Create("Client contrats");
        var sites=new ConstructionSiteService(db.Factory);
        var site=sites.Create("Chantier contrat");
        var projects=new ProjectService(db.Factory);
        var project=projects.Create("Projet contrat",client.Id,site.Id);
        var contracts=new ContractService(db.Factory);
        var created=contracts.Create("Marché peinture",client.Id,project.Id,site.Id,amount:125000,currency:"DZD");
        Assert.StartsWith($"CTR-{DateTime.UtcNow.Year}-",created.ContractNumber);
        Assert.Equal(client.Id,created.ClientId);
        Assert.Equal(project.Id,created.ProjectId);
        Assert.Equal(site.Id,created.SiteId);
        Assert.Equal(1,contracts.List().Count);
        var updated=contracts.Update(created.Id,"Marché peinture révisé",client.Id,project.Id,site.Id,created.ContractNumber,"active",140000,"DZD");
        Assert.Equal(140000,updated!.Amount);
        Assert.Equal("active",updated.Status);
        Assert.Throws<ArgumentException>(()=>contracts.Update(created.Id,"X",status:"invalid"));
        Assert.Throws<ArgumentOutOfRangeException>(()=>contracts.Create("Montant négatif",amount:-1));
        Assert.Throws<ArgumentException>(()=>contracts.Create("Dates inversées",startDateUtc:20,endDateUtc:10));
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(()=>contracts.Create("Numéro dupliqué",contractNumber:created.ContractNumber));
        var reopened=new ContractService(new DatabaseFactory(db.DatabasePath,db.Key));
        Assert.Equal("Marché peinture révisé",reopened.Get(created.Id)!.Title);
        Assert.True(reopened.Archive(created.Id));
        Assert.Empty(reopened.List());
        Assert.Single(reopened.List(includeDeleted:true));
    }

    [Fact]
    public void Contract_list_search_status_and_sort_are_real_filters()
    {
        using var db=new TempDatabase();
        var service=new ContractService(db.Factory);
        service.Create("Peinture atelier",status:"active",amount:200);
        service.Create("Sablage dépôt",status:"draft",amount:100);
        Assert.Single(service.List(search:"atelier",status:"active"));
        Assert.Equal("Sablage dépôt",service.List(sortBy:"title",descending:false).First().Title);
    }
}
