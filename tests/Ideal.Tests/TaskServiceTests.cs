using Ideal.Data;
using Xunit;

namespace Ideal.Tests;

public sealed class TaskServiceTests
{
    [Fact]
    public void Task_crud_completion_archive_delete_restore_and_history_are_persistent()
    {
        using var db = new TempDatabase();
        var calendar = new CalendarService(db.Factory);
        var reminder = calendar.Create("Rappel associé", DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds());
        var service = new TaskService(db.Factory);
        var task = service.Create("Préparer le dossier", "Réunir les documents",
            DateTimeOffset.UtcNow.AddHours(3).ToUnixTimeMilliseconds(), "high", "Administratif", reminder.Id);

        Assert.Equal(reminder.Id, task.ReminderId);
        Assert.Single(service.List(search: "dossier", priority: "high"));
        var updated = service.Update(task.Id, "Dossier prêt", "Vérifier les pièces",
            DateTimeOffset.UtcNow.AddHours(4).ToUnixTimeMilliseconds(), "urgent", "Administratif", reminder.Id);
        Assert.Equal("urgent", updated!.Priority);
        Assert.Equal("Dossier prêt", updated.Title);

        Assert.True(service.Complete(task.Id));
        Assert.False(service.Complete(task.Id));
        Assert.Equal("completed", service.Get(task.Id)!.Status);
        Assert.True(service.Archive(task.Id));
        Assert.Empty(service.List());
        Assert.Single(service.List(includeArchived: true));
        Assert.True(service.Restore(task.Id));
        Assert.Single(service.List());

        Assert.True(service.Delete(task.Id));
        Assert.Empty(service.List());
        Assert.Single(service.List(includeDeleted: true));
        Assert.True(service.Restore(task.Id));
        Assert.Equal("completed", service.Get(task.Id)!.Status);

        var history = service.History(task.Id);
        Assert.Contains(history, x => x.Action == "created");
        Assert.Contains(history, x => x.Action == "updated");
        Assert.Contains(history, x => x.Action == "completed");
        Assert.Contains(history, x => x.Action == "archived");
        Assert.Contains(history, x => x.Action == "deleted");
        Assert.Contains(history, x => x.Action == "restored");
    }

    [Fact]
    public void Reminder_and_task_attachments_use_encrypted_blob_store()
    {
        using var db = new TempDatabase();
        var reminder = new CalendarService(db.Factory).Create("Rappel avec pièce jointe",
            DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds());
        var task = new TaskService(db.Factory).Create("Tâche avec pièce jointe");
        var blobs = new BlobStore(db.Factory, db.Directory, db.Key);
        var attachments = new EntityAttachmentService(db.Factory, blobs);
        var reminderFile = attachments.Add("reminder", reminder.Id, "convocation.pdf", new byte[] { 1, 2, 3 }, "application/pdf");
        var taskFile = attachments.Add("task", task.Id, "note.txt", new byte[] { 4, 5, 6 }, "text/plain");

        Assert.Single(attachments.List("reminder", reminder.Id));
        Assert.Single(attachments.List("task", task.Id));
        Assert.Equal(new byte[] { 1, 2, 3 }, attachments.Download(reminderFile.Id, "reminder", reminder.Id)!.Content);
        Assert.Equal(new byte[] { 4, 5, 6 }, attachments.Download(taskFile.Id, "task", task.Id)!.Content);
    }

    [Fact]
    public void Invalid_task_title_and_priority_are_rejected()
    {
        using var db = new TempDatabase();
        var service = new TaskService(db.Factory);
        Assert.Throws<ArgumentException>(() => service.Create(" "));
        Assert.Throws<ArgumentException>(() => service.Create("Task", priority: "critical"));
    }
}
