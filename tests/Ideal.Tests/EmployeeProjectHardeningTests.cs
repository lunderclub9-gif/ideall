using Ideal.Data;
using Xunit;

namespace Ideal.Tests;

public sealed class EmployeeProjectHardeningTests
{
    [Fact]
    public void Team_requires_one_active_leader_and_rejects_duplicate_members()
    {
        using var db = new TempDatabase();
        var employees = new EmployeeService(db.Factory);
        var leader = employees.Create("Amine", "Chef");
        var worker = employees.Create("Sara", "Equipe");
        var project = new ProjectService(db.Factory).Create("Chantier Résine");
        var projects = new ProjectService(db.Factory);

        Assert.Throws<ArgumentException>(() => projects.SetTeam(project.Id, new[] { (leader.Id, (string?)"Chef", false) }));
        Assert.Throws<ArgumentException>(() => projects.SetTeam(project.Id, new[] { (leader.Id, (string?)"Chef", true), (worker.Id, (string?)"Chef adjoint", true) }));
        Assert.Throws<ArgumentException>(() => projects.SetTeam(project.Id, new[] { (leader.Id, (string?)"Chef", true), (leader.Id, (string?)"Ouvrier", false) }));

        projects.SetTeam(project.Id, new[] { (leader.Id, (string?)"Chef", true), (worker.Id, (string?)"Applicateur", false) });
        Assert.Equal(1, projects.Team(project.Id).Count(x => x.IsLeader));
        Assert.Equal(2, projects.Team(project.Id).Count);
    }

    [Fact]
    public void Team_rejects_archived_or_inactive_employee_without_destroying_existing_team()
    {
        using var db = new TempDatabase();
        var employees = new EmployeeService(db.Factory);
        var leader = employees.Create("Nora", "Leader");
        var worker = employees.Create("Yanis", "Actif");
        var projects = new ProjectService(db.Factory);
        var project = projects.Create("Projet Test");
        projects.SetTeam(project.Id, new[] { (leader.Id, (string?)"Chef", true), (worker.Id, (string?)"Ouvrier", false) });

        employees.Update(worker.Id, "Yanis", "Actif", status: "inactive");
        Assert.Throws<ArgumentException>(() => projects.SetTeam(project.Id, new[] { (leader.Id, (string?)"Chef", true), (worker.Id, (string?)"Ouvrier", false) }));
        Assert.Equal(2, projects.Team(project.Id).Count);
    }

    [Fact]
    public void Employee_email_and_site_coordinates_are_validated()
    {
        using var db = new TempDatabase();
        var employees = new EmployeeService(db.Factory);
        Assert.Throws<ArgumentException>(() => employees.Create("Ali", "Nom", email: "pas-une-adresse"));

        var sites = new ConstructionSiteService(db.Factory);
        Assert.Throws<ArgumentException>(() => sites.Create("Site test", latitude: 36.7));
        Assert.Throws<ArgumentOutOfRangeException>(() => sites.Create("Site test", latitude: 120, longitude: 3));
        var site = sites.Create("Site test", latitude: 36.7, longitude: 4.9);
        var updated = sites.Update(site.Id, "Site rénové", city: "Béjaïa", latitude: 36.75, longitude: 4.95, status: "paused", progress: 40);
        Assert.Equal("Béjaïa", updated!.City);
        Assert.Equal("paused", updated.Status);
        Assert.Equal(40, updated.Progress);
        Assert.Throws<ArgumentException>(() => sites.Update(site.Id, "Site rénové", status: "unknown"));
        Assert.Throws<ArgumentOutOfRangeException>(() => sites.Update(site.Id, "Site rénové", progress: 101));
        Assert.Single(sites.List(status: "paused"));
        var reopened = new ConstructionSiteService(new DatabaseFactory(db.DatabasePath, db.Key));
        Assert.Equal(40, reopened.Get(site.Id)!.Progress);
        Assert.True(sites.Archive(site.Id));
        Assert.Empty(sites.List());
        Assert.Single(sites.List(includeDeleted: true));
    }

    [Fact]
    public void Project_update_budget_dates_and_progress_persist_after_reopen()
    {
        using var db = new TempDatabase();
        var projects = new ProjectService(db.Factory);
        var project = projects.Create("Projet initial", budget: 100000, currency: "DZD");
        var updated = projects.Update(project.Id, "Projet final", startDateUtc: 100, endDateUtc: 200, budget: 250000, currency: "DZD", status: "active", progress: 45);
        Assert.Equal(45, updated!.Progress);
        Assert.Equal(250000, updated.Budget);
        Assert.Throws<ArgumentOutOfRangeException>(() => projects.Update(project.Id, "Projet final", budget: -1));
        var reopened = new ProjectService(new DatabaseFactory(db.DatabasePath, db.Key));
        Assert.Equal("Projet final", reopened.Get(project.Id)!.Name);
    }
}