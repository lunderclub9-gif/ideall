using Ideal.Data;
using Xunit;

namespace Ideal.Tests;

public sealed class CalendarServiceLifecycleTests
{
    [Fact]
    public void Manual_reminder_creates_persistent_occurrence_and_notification()
    {
        using var db = new TempDatabase();
        var service = new CalendarService(db.Factory);
        var due = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeMilliseconds();

        var reminder = service.Create("Rendez-vous client", due, "Préparer le dossier");

        Assert.Equal("Rendez-vous client", service.Get(reminder.Id)!.Title);
        Assert.Single(service.ListRules());
        var events = service.ListEvents(due - 1, due + 1);
        Assert.Single(events);
        Assert.Equal("pending", events[0].Status);
        var notifications = service.Notifications();
        Assert.Single(notifications);
        Assert.Equal("unread", notifications[0].Status);
        Assert.Equal(events[0].OccurrenceId, notifications[0].OccurrenceId);
    }

    [Fact]
    public void Update_snooze_complete_and_notification_read_are_persistent()
    {
        using var db = new TempDatabase();
        var service = new CalendarService(db.Factory);
        var due = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds();
        var reminder = service.Create("Ancien titre", due, "Description initiale");
        var occurrence = Assert.Single(service.ListEvents(due - 1, due + 1));

        var movedDue = DateTimeOffset.UtcNow.AddHours(3).ToUnixTimeMilliseconds();
        var updated = service.Update(reminder.Id, "Nouveau titre", movedDue, "Description modifiée");
        Assert.Equal("Nouveau titre", updated!.Title);
        Assert.Empty(service.ListEvents(due - 1, due + 1));
        Assert.Single(service.ListEvents(movedDue - 1, movedDue + 1));

        var snoozeUntil = DateTimeOffset.UtcNow.AddHours(5).ToUnixTimeMilliseconds();
        Assert.True(service.Snooze(occurrence.OccurrenceId, snoozeUntil));
        var snoozed = Assert.Single(service.ListEvents(snoozeUntil - 1, snoozeUntil + 1));
        Assert.Equal("snoozed", snoozed.Status);

        Assert.True(service.Complete(occurrence.OccurrenceId));
        Assert.False(service.Complete(occurrence.OccurrenceId));
        var notification = Assert.Single(service.Notifications());
        Assert.Equal("read", notification.Status);
        Assert.NotNull(notification.ReadAtUtc);
    }

    [Fact]
    public void Archive_hides_manual_reminder_and_keeps_recoverable_record()
    {
        using var db = new TempDatabase();
        var service = new CalendarService(db.Factory);
        var due = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds();
        var reminder = service.Create("À archiver", due);

        Assert.True(service.Archive(reminder.Id));
        Assert.False(service.Archive(reminder.Id));
        Assert.Empty(service.ListRules());
        Assert.Single(service.ListRules(includeDeleted: true));
        Assert.Empty(service.ListEvents(due - 1, due + 1));
    }

    [Fact]
    public void Business_deadline_generation_is_idempotent()
    {
        using var db = new TempDatabase();
        var due = DateTimeOffset.UtcNow.AddDays(5).ToUnixTimeMilliseconds();
        var contracts = new ContractService(db.Factory);
        contracts.Create("Contrat à échéance", status: "active", endDateUtc: due);
        var fleet = new FleetAssetService(db.Factory);
        fleet.Create("vehicle", "Véhicule de service", registration: "123-456-16", maintenanceDueUtc: due);

        var service = new CalendarService(db.Factory);
        Assert.Equal(2, service.RefreshBusinessReminders(10));
        Assert.Equal(0, service.RefreshBusinessReminders(10));
        Assert.Equal(2, service.ListRules().Count);
        Assert.Equal(2, service.Notifications().Count);
    }

    [Fact]
    public void Invalid_reminder_dates_and_snooze_are_rejected()
    {
        using var db = new TempDatabase();
        var service = new CalendarService(db.Factory);
        var due = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds();
        Assert.Throws<ArgumentException>(() => service.Create(" ", due));
        Assert.Throws<ArgumentException>(() => service.Create("Invalid interval", due, endAtUtc: due - 1));
        var reminder = service.Create("Valid", due);
        var occurrence = Assert.Single(service.ListEvents(due - 1, due + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => service.Snooze(occurrence.OccurrenceId, DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds()));
    }
    [Fact]
    public void Recurring_reminder_materializes_timezone_aware_occurrences_without_duplicates()
    {
        using var db = new TempDatabase();
        var service = new CalendarService(db.Factory);
        var start = new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var reminder = service.CreateRecurring("Rappel quotidien", start, "FREQ=DAILY;INTERVAL=2",
            "UTC", "Suivi", priority: "high", category: "Personnel", labels: new[] { "appel", "important" });

        var end = DateTimeOffset.FromUnixTimeMilliseconds(start).AddDays(7).ToUnixTimeMilliseconds();
        Assert.Equal(4, service.MaterializeRecurringOccurrences(start, end));
        Assert.Equal(0, service.MaterializeRecurringOccurrences(start, end));
        var events = service.ListEvents(start - 1, end + 1);
        Assert.Equal(4, events.Count);
        Assert.All(events, item => Assert.Equal(reminder.Id, item.RuleId));
        Assert.Equal(4, service.Notifications().Count);
    }

    [Fact]
    public void Dismissal_and_reminder_history_are_persisted()
    {
        using var db = new TempDatabase();
        var service = new CalendarService(db.Factory);
        var due = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeMilliseconds();
        var reminder = service.Create("Reminder history", due);
        var occurrence = Assert.Single(service.ListEvents(due - 1, due + 1));

        Assert.True(service.Dismiss(occurrence.OccurrenceId));
        Assert.False(service.Dismiss(occurrence.OccurrenceId));
        Assert.Equal("dismissed", Assert.Single(service.ListEvents(due - 1, due + 1)).Status);
        Assert.Equal("dismissed", Assert.Single(service.Notifications()).Status);
        Assert.Contains(service.History(reminder.Id), x => x.Action == "created");
        Assert.Contains(service.History(reminder.Id), x => x.Action == "dismissed");
    }

}
