using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record TaskRecord(
    string Id, string Title, string? Description, long? DueAtUtc, string Priority,
    string? Category, string Status, string? ReminderId, long CreatedAtUtc,
    long UpdatedAtUtc, long? CompletedAtUtc, long? ArchivedAtUtc, long? DeletedAtUtc);

public sealed record TaskHistoryRecord(string Id, string TaskId, string Action, string DetailsJson, long CreatedAtUtc);

/// <summary>Lightweight personal tasks; intentionally independent from ERP project workflows.</summary>
public sealed class TaskService(DatabaseFactory factory)
{
    private const string Columns = "id,title,description,due_at,priority,category,status,reminder_id,created_at,updated_at,completed_at,archived_at,deleted_at";
    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static string? N(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static long? L(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);

    public TaskRecord Create(string title, string? description = null, long? dueAtUtc = null,
        string priority = "normal", string? category = null, string? reminderId = null)
    {
        Validate(title, priority);
        var id = Guid.NewGuid().ToString("N");
        var now = Now();
        using var c = factory.Open();
        using var tx = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = "INSERT INTO task(id,title,description,due_at,priority,category,status,reminder_id,created_at,updated_at) VALUES($id,$title,$description,$due,$priority,$category,'open',$reminder,$now,$now);";
        Bind(q, id, title, description, dueAtUtc, priority, category, reminderId, now);
        q.ExecuteNonQuery();
        AddHistory(c, tx, id, "created", new { title = title.Trim() }, now);
        tx.Commit();
        return Get(id)!;
    }

    public TaskRecord? Update(string id, string title, string? description = null, long? dueAtUtc = null,
        string priority = "normal", string? category = null, string? reminderId = null)
    {
        Validate(title, priority);
        var now = Now();
        using var c = factory.Open();
        using var tx = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = "UPDATE task SET title=$title,description=$description,due_at=$due,priority=$priority,category=$category,reminder_id=$reminder,updated_at=$now WHERE id=$id AND deleted_at IS NULL AND archived_at IS NULL;";
        Bind(q, id, title, description, dueAtUtc, priority, category, reminderId, now);
        if (q.ExecuteNonQuery() == 0) return null;
        AddHistory(c, tx, id, "updated", new { title = title.Trim(), dueAtUtc, priority, category, reminderId }, now);
        tx.Commit();
        return Get(id);
    }

    public TaskRecord? Get(string id)
    {
        using var c = factory.Open();
        using var q = c.CreateCommand();
        q.CommandText = $"SELECT {Columns} FROM task WHERE id=$id;";
        q.Parameters.AddWithValue("$id", id);
        using var r = q.ExecuteReader();
        return r.Read() ? Read(r) : null;
    }

    public IReadOnlyList<TaskRecord> List(string? search = null, string? status = null,
        string? priority = null, string? category = null, bool includeArchived = false, bool includeDeleted = false)
    {
        using var c = factory.Open();
        using var q = c.CreateCommand();
        q.CommandText = $"SELECT {Columns} FROM task WHERE ($deleted=1 OR deleted_at IS NULL) AND ($archived=1 OR archived_at IS NULL) AND ($status='' OR status=$status) AND ($priority='' OR priority=$priority) AND ($category='' OR category=$category) AND ($search='' OR lower(title||' '||coalesce(description,'')||' '||coalesce(category,'')) LIKE '%'||lower($search)||'%') ORDER BY CASE WHEN due_at IS NULL THEN 1 ELSE 0 END,due_at,title;";
        q.Parameters.AddWithValue("$deleted", includeDeleted ? 1 : 0);
        q.Parameters.AddWithValue("$archived", includeArchived ? 1 : 0);
        q.Parameters.AddWithValue("$status", status?.Trim() ?? "");
        q.Parameters.AddWithValue("$priority", priority?.Trim() ?? "");
        q.Parameters.AddWithValue("$category", category?.Trim() ?? "");
        q.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        using var r = q.ExecuteReader();
        var rows = new List<TaskRecord>();
        while (r.Read()) rows.Add(Read(r));
        return rows;
    }

    public bool Complete(string id)
    {
        var now = Now();
        using var c = factory.Open();
        using var tx = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = "UPDATE task SET status='completed',completed_at=$now,updated_at=$now WHERE id=$id AND status='open' AND deleted_at IS NULL AND archived_at IS NULL;";
        q.Parameters.AddWithValue("$now", now);
        q.Parameters.AddWithValue("$id", id);
        if (q.ExecuteNonQuery() == 0) return false;
        AddHistory(c, tx, id, "completed", new { completedAtUtc = now }, now);
        tx.Commit();
        return true;
    }

    public bool Archive(string id)
    {
        var now = Now();
        using var c = factory.Open();
        using var tx = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = "UPDATE task SET archived_at=$now,updated_at=$now WHERE id=$id AND archived_at IS NULL AND deleted_at IS NULL;";
        q.Parameters.AddWithValue("$now", now);
        q.Parameters.AddWithValue("$id", id);
        if (q.ExecuteNonQuery() == 0) return false;
        AddHistory(c, tx, id, "archived", new { archivedAtUtc = now }, now);
        tx.Commit();
        return true;
    }

    public bool Delete(string id)
    {
        var now = Now();
        using var c = factory.Open();
        using var tx = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = "UPDATE task SET deleted_at=$now,updated_at=$now WHERE id=$id AND deleted_at IS NULL;";
        q.Parameters.AddWithValue("$now", now);
        q.Parameters.AddWithValue("$id", id);
        if (q.ExecuteNonQuery() == 0) return false;
        AddHistory(c, tx, id, "deleted", new { deletedAtUtc = now }, now);
        tx.Commit();
        return true;
    }

    public bool Restore(string id)
    {
        var now = Now();
        using var c = factory.Open();
        using var tx = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = "UPDATE task SET deleted_at=NULL,archived_at=NULL,updated_at=$now WHERE id=$id AND (deleted_at IS NOT NULL OR archived_at IS NOT NULL);";
        q.Parameters.AddWithValue("$now", now);
        q.Parameters.AddWithValue("$id", id);
        if (q.ExecuteNonQuery() == 0) return false;
        AddHistory(c, tx, id, "restored", new { restoredAtUtc = now }, now);
        tx.Commit();
        return true;
    }

    public IReadOnlyList<TaskHistoryRecord> History(string taskId)
    {
        using var c = factory.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT id,task_id,action,details_json,created_at FROM task_history WHERE task_id=$id ORDER BY created_at,id;";
        q.Parameters.AddWithValue("$id", taskId);
        using var r = q.ExecuteReader();
        var rows = new List<TaskHistoryRecord>();
        while (r.Read()) rows.Add(new TaskHistoryRecord(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4)));
        return rows;
    }

    private static void Validate(string title, string priority)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200)
            throw new ArgumentException("Le titre de la tâche est obligatoire (200 caractères maximum).", nameof(title));
        if (priority is not ("low" or "normal" or "high" or "urgent"))
            throw new ArgumentException("Priorité de tâche invalide.", nameof(priority));
    }

    private static void Bind(SqliteCommand q, string id, string title, string? description,
        long? due, string priority, string? category, string? reminderId, long now)
    {
        q.Parameters.AddWithValue("$id", id);
        q.Parameters.AddWithValue("$title", title.Trim());
        q.Parameters.AddWithValue("$description", (object?)Blank(description) ?? DBNull.Value);
        q.Parameters.AddWithValue("$due", (object?)due ?? DBNull.Value);
        q.Parameters.AddWithValue("$priority", priority);
        q.Parameters.AddWithValue("$category", (object?)Blank(category) ?? DBNull.Value);
        q.Parameters.AddWithValue("$reminder", (object?)Blank(reminderId) ?? DBNull.Value);
        q.Parameters.AddWithValue("$now", now);
    }

    private static void AddHistory(SqliteConnection c, SqliteTransaction tx, string taskId, string action, object details, long now)
    {
        using var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = "INSERT INTO task_history(id,task_id,action,details_json,created_at) VALUES($id,$task,$action,$details,$now);";
        q.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
        q.Parameters.AddWithValue("$task", taskId);
        q.Parameters.AddWithValue("$action", action);
        q.Parameters.AddWithValue("$details", JsonSerializer.Serialize(details));
        q.Parameters.AddWithValue("$now", now);
        q.ExecuteNonQuery();
    }

    private static TaskRecord Read(SqliteDataReader r) =>
        new(r.GetString(0), r.GetString(1), N(r, 2), L(r, 3), r.GetString(4), N(r, 5),
            r.GetString(6), N(r, 7), r.GetInt64(8), r.GetInt64(9), L(r, 10), L(r, 11), L(r, 12));

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
