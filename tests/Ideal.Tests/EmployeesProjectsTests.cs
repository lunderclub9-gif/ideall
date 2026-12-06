using Ideal.Data;
using Xunit;

namespace Ideal.Tests;

public sealed class EmployeesProjectsTests
{
    [Fact]
    public void Employee_profile_crud_search_and_archive_persist()
    {
        using var db = new TempDatabase();
        var service = new EmployeeService(db.Factory);
        var employee = service.Create("Nadia", "Martin", "Conductrice de travaux", email: "nadia@example.test", emergencyName: "Ali Martin", emergencyPhone: "0600000000", bankDetails: "IBAN-TEST", insuranceDetails: "Mutuelle-TEST", status: "active");
        Assert.Equal("Conductrice de travaux", service.List(search: "nadia").Single().JobTitle);
        var updated = service.Update(employee.Id, "Nadia", "Martin", status: "leave", notes: "Congé");
        Assert.Equal("leave", updated!.Status);
        Assert.True(service.Archive(employee.Id));
        Assert.Empty(service.List());
        Assert.Single(service.List(includeDeleted: true));
        var reopened = new EmployeeService(new DatabaseFactory(db.DatabasePath, db.Key));
        Assert.Equal("Martin", reopened.List(includeDeleted: true).Single().LastName);
    }

    [Fact]
    public void Employee_validation_rejects_invalid_profile()
    {
        using var db = new TempDatabase();
        var service = new EmployeeService(db.Factory);
        Assert.Throws<ArgumentException>(() => service.Create("", "Nom"));
        Assert.Throws<ArgumentException>(() => service.Create("Prénom", "Nom", status: "unknown"));
    }

    [Fact]
    public void Project_site_and_team_crud_persist_and_validate()
    {
        using var db = new TempDatabase();
        var clients = new ClientService(db.Factory);
        var client = clients.Create("Client Projet");
        var employees = new EmployeeService(db.Factory);
        var manager = employees.Create("Lina", "Chef");
        var worker = employees.Create("Omar", "Equipe");
        var sites = new ConstructionSiteService(db.Factory);
        var site = sites.Create("Chantier Central", city: "Lyon", postalCode: "69000");
        var projects = new ProjectService(db.Factory);
        var project = projects.Create("Projet Alpha", client.Id, site.Id, manager.Id, 100, 200, 125000, "EUR", "active", 25);
        Assert.Equal(25, projects.List(status: "active").Single().Progress);
        projects.SetTeam(project.Id, new[] { (manager.Id, (string?)"Responsable", true), (worker.Id, (string?)"Ouvrier", false) });
        Assert.Equal(2, projects.Team(project.Id).Count);
        Assert.True(projects.Archive(project.Id));
        Assert.Empty(projects.List());
        Assert.Throws<ArgumentException>(() => projects.Create("Dates invalides", endDateUtc: 1, startDateUtc: 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => projects.Create("Progression invalide", progress: 101));
        var reopened = new ProjectService(new DatabaseFactory(db.DatabasePath, db.Key));
        Assert.Equal("Projet Alpha", reopened.List(includeDeleted: true).Single().Name);
    }
}
