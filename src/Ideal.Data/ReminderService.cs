using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record ReminderRuleRecord(string Id, string Title, string? Description, string Rrule, long StartAtUtc, long? EndAtUtc, string? DocumentId, string? ClientId, string? VehicleId, long CreatedAtUtc, long UpdatedAtUtc, long? DeletedAtUtc);
public sealed record ReminderOccurrenceRecord(string Id, string RuleId, long DueAtUtc, string Status, long? SnoozedUntilUtc, long? CompletedAtUtc, long CreatedAtUtc);

public sealed class ReminderService(DatabaseFactory factory)
{
    public ReminderRuleRecord CreateRule(string title, string rrule, long startAtUtc, string? description = null, long? endAtUtc = null, string? documentId = null, string? clientId = null, string? vehicleId = null)
    {
        var id = Guid.NewGuid().ToString("N"); var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using var c = factory.Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO reminder_rule(id,title,description,rrule,start_at,end_at,document_id,client_id,vehicle_id,created_at,updated_at) VALUES($id,$t,$d,$r,$s,$e,$doc,$cl,$v,$now,$now);";
        cmd.Parameters.AddWithValue("$id", id); cmd.Parameters.AddWithValue("$t", title); cmd.Parameters.AddWithValue("$d", (object?)description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$r", rrule); cmd.Parameters.AddWithValue("$s", startAtUtc); cmd.Parameters.AddWithValue("$e", (object?)endAtUtc ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$doc", (object?)documentId ?? DBNull.Value); cmd.Parameters.AddWithValue("$cl", (object?)clientId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$v", (object?)vehicleId ?? DBNull.Value); cmd.Parameters.AddWithValue("$now", now);
        cmd.ExecuteNonQuery();
        return new ReminderRuleRecord(id, title, description, rrule, startAtUtc, endAtUtc, documentId, clientId, vehicleId, now, now, null);
    }

    public IReadOnlyList<ReminderRuleRecord> ListRules(bool includeDeleted = false)
    {
        using var c = factory.Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id,title,description,rrule,start_at,end_at,document_id,client_id,vehicle_id,created_at,updated_at,deleted_at FROM reminder_rule " + (includeDeleted ? "" : "WHERE deleted_at IS NULL ") + "ORDER BY start_at;";
        var list = new List<ReminderRuleRecord>(); using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new ReminderRuleRecord(r.GetString(0), r.GetString(1), r.IsDBNull(2)?null:r.GetString(2), r.GetString(3), r.GetInt64(4), r.IsDBNull(5)?null:r.GetInt64(5), r.IsDBNull(6)?null:r.GetString(6), r.IsDBNull(7)?null:r.GetString(7), r.IsDBNull(8)?null:r.GetString(8), r.GetInt64(9), r.GetInt64(10), r.IsDBNull(11)?null:r.GetInt64(11)));
        return list;
    }

    public ReminderOccurrenceRecord AddOccurrence(string ruleId, long dueAtUtc)
    {
        var id = Guid.NewGuid().ToString("N"); var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using var c = factory.Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO reminder_occurrence(id,rule_id,due_at,created_at) VALUES($id,$r,$d,$now);";
        cmd.Parameters.AddWithValue("$id", id); cmd.Parameters.AddWithValue("$r", ruleId); cmd.Parameters.AddWithValue("$d", dueAtUtc); cmd.Parameters.AddWithValue("$now", now);
        cmd.ExecuteNonQuery();
        return new ReminderOccurrenceRecord(id, ruleId, dueAtUtc, "pending", null, null, now);
    }

    public IReadOnlyList<ReminderOccurrenceRecord> OccurrencesDue(long upToUtc, string? status = null)
    {
        using var c = factory.Open(); using var cmd = c.CreateCommand();
        var where = "WHERE due_at <= $u" + (status is null ? "" : " AND status = $st");
        cmd.CommandText = "SELECT id,rule_id,due_at,status,snoozed_until,completed_at,created_at FROM reminder_occurrence " + where + " ORDER BY due_at;";
        cmd.Parameters.AddWithValue("$u", upToUtc);
        if (status is not null) cmd.Parameters.AddWithValue("$st", status);
        var list = new List<ReminderOccurrenceRecord>(); using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new ReminderOccurrenceRecord(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetString(3), r.IsDBNull(4)?null:r.GetInt64(4), r.IsDBNull(5)?null:r.GetInt64(5), r.GetInt64(6)));
        return list;
    }

    public bool Complete(string occurrenceId) { using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="UPDATE reminder_occurrence SET status='completed', completed_at=$now WHERE id=$id;"; cmd.Parameters.AddWithValue("$now",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); cmd.Parameters.AddWithValue("$id",occurrenceId); return cmd.ExecuteNonQuery()>0; }
    public bool Snooze(string occurrenceId, long untilUtc) { using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="UPDATE reminder_occurrence SET status='snoozed', snoozed_until=$u WHERE id=$id;"; cmd.Parameters.AddWithValue("$u",untilUtc); cmd.Parameters.AddWithValue("$id",occurrenceId); return cmd.ExecuteNonQuery()>0; }
}