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
        Assert.Equal("Peinture atelier",service.List(sortBy:"title",descending:false).First().Title);
    }
}


public sealed class InvoiceFinancialServiceTests
{
    [Fact]
    public void Vat_quotations_invoices_partial_payments_and_balances_are_exact_and_persistent()
    {
        using var db=new TempDatabase();
        var client=new ClientService(db.Factory).Create("Client financier");
        var finance=new InvoiceFinancialService(db.Factory);
        Assert.Equal(19m,finance.GetTaxRate());
        var invoice=finance.Create("invoice",client.Id,htAmount:1000m);
        Assert.StartsWith($"FAC-{DateTime.UtcNow.Year}-",invoice.InvoiceNumber);
        Assert.Equal(190m,invoice.TvaAmount);
        Assert.Equal(1190m,invoice.TtcAmount);
        Assert.True(finance.Issue(invoice.Id));
        finance.AddPayment(invoice.Id,500m,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),"virement");
        var partial=finance.Get(invoice.Id)!;
        Assert.Equal("partial",partial.Status);
        Assert.Equal(500m,partial.PaidAmount);
        Assert.Equal(690m,partial.OutstandingAmount);
        Assert.Throws<InvalidOperationException>(()=>finance.AddPayment(invoice.Id,700m,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        finance.AddPayment(invoice.Id,690m,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),"espèces");
        var paid=finance.Get(invoice.Id)!;
        Assert.Equal("paid",paid.Status);
        Assert.Equal(0m,paid.OutstandingAmount);
        Assert.Equal(2,finance.Payments(invoice.Id).Count);
        var quote=finance.Create("quotation",client.Id,htAmount:200m,tvaRate:9m);
        Assert.StartsWith($"DEV-{DateTime.UtcNow.Year}-",quote.InvoiceNumber);
        Assert.Equal(18m,quote.TvaAmount);
        Assert.Throws<ArgumentOutOfRangeException>(()=>finance.SetTaxRate(101m));
        finance.SetTaxRate(9m);
        Assert.Equal(9m,new InvoiceFinancialService(new DatabaseFactory(db.DatabasePath,db.Key)).GetTaxRate());
    }

    [Fact]
    public void Invoice_lines_recalculate_totals_and_prevent_invalid_financial_data()
    {
        using var db=new TempDatabase();
        var client=new ClientService(db.Factory).Create("Client lignes");
        var service=new InvoiceFinancialService(db.Factory);
        var invoice=service.Create("invoice",client.Id);
        var line=service.AddLine(invoice.Id,"Prestation epoxy",2m,500m);
        Assert.Equal(1000m,line.LineTotalHt);
        Assert.Equal(1190m,service.Get(invoice.Id)!.TtcAmount);
        Assert.Throws<ArgumentOutOfRangeException>(()=>service.AddLine(invoice.Id,"Quantité négative",-1m,10m));
        Assert.Throws<ArgumentOutOfRangeException>(()=>service.Create("invoice",client.Id,htAmount:-10m));
        Assert.Throws<ArgumentException>(()=>service.Create("unknown",client.Id));
    }
}


public sealed class FleetAssetServiceTests
{
    [Fact]
    public void Vehicle_and_equipment_crud_assignment_expenses_and_persistence()
    {
        using var db=new TempDatabase();
        var employee=new EmployeeService(db.Factory).Create("Amine","Chauffeur");
        var project=new ProjectService(db.Factory).Create("Projet flotte");
        var fleet=new FleetAssetService(db.Factory);
        var vehicle=fleet.Create("vehicle","Camion",registration:"123-456-16",assignedEmployeeId:employee.Id,projectId:project.Id,insuranceExpiryUtc:100,inspectionExpiryUtc:200);
        Assert.Equal(employee.Id,vehicle.AssignedEmployeeId);
        Assert.Equal(project.Id,vehicle.ProjectId);
        fleet.AddExpense(vehicle.Id,2500m,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),"maintenance","Garage local");
        Assert.Single(fleet.Expenses(vehicle.Id));
        var updated=fleet.Update(vehicle.Id,"vehicle","Camion atelier",registration:"123-456-16",status:"maintenance");
        Assert.Equal("maintenance",updated!.Status);
        var equipment=fleet.Create("equipment","Ponceuse",serialNumber:"SN-2026-01",purchaseValue:12500m);
        Assert.Single(fleet.List("equipment",search:"Ponceuse"));
        var reopened=new FleetAssetService(new DatabaseFactory(db.DatabasePath,db.Key));
        Assert.Equal(12500m,reopened.Get(equipment.Id)!.PurchaseValue);
        Assert.Throws<ArgumentException>(()=>fleet.Create("vehicle","Sans immatriculation"));
        Assert.Throws<ArgumentOutOfRangeException>(()=>fleet.AddExpense(vehicle.Id,-1m,0,"fuel"));
        Assert.True(fleet.Archive(vehicle.Id));
    }
}


public sealed class CalendarServiceTests
{
    [Fact]
    public void Manual_reminders_notifications_and_snooze_are_persistent()
    {
        using var db=new TempDatabase();
        var service=new CalendarService(db.Factory);
        var due=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+3600000;
        var reminder=service.Create("Contrôle assurance",due,"Renouvellement assurance");
        Assert.Single(service.ListRules());
        var evt=Assert.Single(service.ListEvents(due-1000,due+1000));
        Assert.Equal(reminder.Id,evt.RuleId);
        Assert.Single(service.Notifications(unreadOnly:true));
        Assert.True(service.Snooze(evt.OccurrenceId,due+3600000));
        Assert.Equal(due+3600000,Assert.Single(service.ListEvents(due+3599000,due+3601000)).DueAtUtc);
        var reopened=new CalendarService(new DatabaseFactory(db.DatabasePath,db.Key));
        var notification=Assert.Single(reopened.Notifications(unreadOnly:true));
        Assert.True(reopened.MarkRead(notification.Id));
        Assert.True(reopened.Complete(evt.OccurrenceId));
        Assert.Empty(reopened.Notifications(unreadOnly:true));
    }

    [Fact]
    public void Business_deadline_refresh_is_idempotent()
    {
        using var db=new TempDatabase();
        var client=new ClientService(db.Factory).Create("Client échéance");
        var contract=new ContractService(db.Factory).Create("Contrat échéance",client.Id,status:"active",endDateUtc:DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+86400000);
        var service=new CalendarService(db.Factory);
        Assert.True(service.RefreshBusinessReminders(45)>=1);
        var first=service.ListRules().Count;
        service.RefreshBusinessReminders(45);
        Assert.Equal(first,service.ListRules().Count);
        Assert.Contains(service.ListRules(),x=>x.SourceType=="contract"&&x.SourceId==contract.Id);
    }
}


public sealed class CalendarBusinessDeadlineTests
{
    [Fact]
    public void Invoice_and_fleet_deadlines_are_materialized_as_calendar_events()
    {
        using var db=new TempDatabase();
        var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var client=new ClientService(db.Factory).Create("Client calendrier");
        var finance=new InvoiceFinancialService(db.Factory);
        var invoice=finance.Create("invoice",client.Id,htAmount:1000m,issuedAtUtc:now,dueAtUtc:now+2*86400000);
        finance.Issue(invoice.Id);
        var fleet=new FleetAssetService(db.Factory);
        var asset=fleet.Create("vehicle","Camion calendrier",registration:"CAL-001",
            maintenanceDueUtc:now+3*86400000,insuranceExpiryUtc:now+4*86400000,inspectionExpiryUtc:now+5*86400000);
        var calendar=new CalendarService(db.Factory);
        Assert.True(calendar.RefreshBusinessReminders(45)>=4);
        var events=calendar.ListEvents(now,now+10*86400000);
        Assert.Contains(events,x=>x.SourceType=="invoice"&&x.SourceId==invoice.Id&&x.EventType=="due");
        Assert.Contains(events,x=>x.SourceId==asset.Id&&x.EventType=="maintenance");
        Assert.Contains(events,x=>x.SourceId==asset.Id&&x.EventType=="insurance");
        Assert.Contains(events,x=>x.SourceId==asset.Id&&x.EventType=="inspection");
    }
}
