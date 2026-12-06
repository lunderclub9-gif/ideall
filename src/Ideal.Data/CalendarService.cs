using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record CalendarEventRecord(string OccurrenceId,string RuleId,string Title,string? Description,long DueAtUtc,string Status,long? SnoozedUntilUtc,string? SourceType,string? SourceId,string? EventType,string? NotificationId,string? NotificationStatus);
public sealed record NotificationRecord(string Id,string OccurrenceId,string Title,string? Body,long DueAtUtc,string Status,long? ReadAtUtc,long CreatedAtUtc);
public sealed record ReminderHistoryRecord(string Id,string RuleId,string? OccurrenceId,string Action,string DetailsJson,long CreatedAtUtc);
public sealed record CalendarReminderRecord(string Id,string Title,string? Description,long StartAtUtc,long? EndAtUtc,string? SourceType,string? SourceId,string? EventType,long CreatedAtUtc,long UpdatedAtUtc,long? DeletedAtUtc,string Rrule="ONCE",string TimeZoneId="UTC",string Priority="normal",string? Category=null,string LabelsJson="[]");

/// <summary>Persistent agenda, notification inbox and reminders derived from business deadlines.</summary>
public sealed class CalendarService(DatabaseFactory factory)
{
    private static long Now()=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static string? N(SqliteDataReader r,int i)=>r.IsDBNull(i)?null:r.GetString(i);

    public CalendarReminderRecord Create(string title,long startAtUtc,string? description=null,long? endAtUtc=null)
    {
        Validate(title,startAtUtc,endAtUtc);var id=Guid.NewGuid().ToString("N");var now=Now();
        using var c=factory.Open();using var tx=c.BeginTransaction();
        using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText="INSERT INTO reminder_rule(id,title,description,rrule,start_at,end_at,created_at,updated_at) VALUES($id,$title,$description,'ONCE',$start,$end,$now,$now);";
        q.Parameters.AddWithValue("$id",id);q.Parameters.AddWithValue("$title",title.Trim());q.Parameters.AddWithValue("$description",(object?)Blank(description)??DBNull.Value);
        q.Parameters.AddWithValue("$start",startAtUtc);q.Parameters.AddWithValue("$end",(object?)endAtUtc??DBNull.Value);q.Parameters.AddWithValue("$now",now);q.ExecuteNonQuery();
        AddOccurrenceAndNotification(c,tx,id,title,description,startAtUtc,now);AddHistory(c,tx,id,null,"created",new{title=title.Trim(),startAtUtc},now);tx.Commit();return Get(id)!;
    }
 
    public CalendarReminderRecord CreateRecurring(
        string title,
        long startAtUtc,
        string recurrenceRule,
        string timeZoneId,
        string? description = null,
        long? endAtUtc = null,
        string priority = "normal",
        string? category = null,
        IReadOnlyList<string>? labels = null)
    {
        Validate(title, startAtUtc, endAtUtc);
        _ = RecurrenceRule.Parse(recurrenceRule);
        if (string.IsNullOrWhiteSpace(timeZoneId))
            throw new ArgumentException("Le fuseau horaire est obligatoire.", nameof(timeZoneId));
        _ = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        if (priority is not ("low" or "normal" or "high" or "urgent"))
            throw new ArgumentException("Priorité invalide.", nameof(priority));
        var id = Guid.NewGuid().ToString("N");
        var now = Now();
        var labelsJson = System.Text.Json.JsonSerializer.Serialize((labels ?? Array.Empty<string>())
            .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        using var c = factory.Open();
        using var tx = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = "INSERT INTO reminder_rule(id,title,description,rrule,start_at,end_at,time_zone_id,priority,category,labels_json,created_at,updated_at) VALUES($id,$title,$description,$rule,$start,$end,$zone,$priority,$category,$labels,$now,$now);";
        q.Parameters.AddWithValue("$id", id);
        q.Parameters.AddWithValue("$title", title.Trim());
        q.Parameters.AddWithValue("$description", (object?)Blank(description) ?? DBNull.Value);
        q.Parameters.AddWithValue("$rule", recurrenceRule.Trim());
        q.Parameters.AddWithValue("$start", startAtUtc);
        q.Parameters.AddWithValue("$end", (object?)endAtUtc ?? DBNull.Value);
        q.Parameters.AddWithValue("$zone", timeZoneId);
        q.Parameters.AddWithValue("$priority", priority);
        q.Parameters.AddWithValue("$category", (object?)Blank(category) ?? DBNull.Value);
        q.Parameters.AddWithValue("$labels", labelsJson);
        q.Parameters.AddWithValue("$now", now);
        q.ExecuteNonQuery();
        AddHistory(c, tx, id, null, "created", new { title = title.Trim(), startAtUtc, recurrenceRule, timeZoneId, priority, category }, now);
        tx.Commit();
        return Get(id)!;
    }

    /// <summary>Materializes recurring occurrences idempotently; safe to call after every service restart.</summary>
    public int MaterializeRecurringOccurrences(long fromUtc, long toUtc, int maxPerRule = 1000)
    {
        if (toUtc < fromUtc) throw new ArgumentException("La fin de période doit suivre le début.");
        if (maxPerRule is < 1 or > 10000) throw new ArgumentOutOfRangeException(nameof(maxPerRule));
        var rules = new List<(string Id, string Title, string? Description, string Rule, long Start, long? End, string Zone)>();
        using (var c = factory.Open())
        using (var q = c.CreateCommand())
        {
            q.CommandText = "SELECT id,title,description,rrule,start_at,end_at,time_zone_id FROM reminder_rule WHERE deleted_at IS NULL AND source_type IS NULL AND rrule<>'ONCE' ORDER BY start_at;";
            using var r = q.ExecuteReader();
            while (r.Read())
                rules.Add((r.GetString(0), r.GetString(1), N(r, 2), r.GetString(3), r.GetInt64(4),
                    r.IsDBNull(5) ? null : r.GetInt64(5), r.GetString(6)));
        }

        var created = 0;
        foreach (var rule in rules)
        {
            var effectiveTo = rule.End.HasValue ? Math.Min(toUtc, rule.End.Value) : toUtc;
            if (effectiveTo < fromUtc || effectiveTo < rule.Start) continue;
            var zone = TimeZoneInfo.FindSystemTimeZoneById(rule.Zone);
            var occurrences = RecurrenceCalculator.Between(
                DateTimeOffset.FromUnixTimeMilliseconds(rule.Start),
                DateTimeOffset.FromUnixTimeMilliseconds(fromUtc),
                DateTimeOffset.FromUnixTimeMilliseconds(effectiveTo),
                rule.Rule, zone, maxPerRule);
            if (occurrences.Count == 0) continue;

            using var c = factory.Open();
            using var tx = c.BeginTransaction();
            foreach (var due in occurrences)
            {
                if (AddOccurrenceAndNotification(c, tx, rule.Id, rule.Title, rule.Description,
                        due.ToUnixTimeMilliseconds(), Now()))
                    created++;
            }
            tx.Commit();
        }
        return created;
    }

    public CalendarReminderRecord? Update(string id,string title,long startAtUtc,string? description=null,long? endAtUtc=null)
    {
        Validate(title,startAtUtc,endAtUtc);var now=Now();using var c=factory.Open();using var tx=c.BeginTransaction();
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="UPDATE reminder_rule SET title=$title,description=$description,start_at=$start,end_at=$end,updated_at=$now WHERE id=$id AND deleted_at IS NULL AND source_type IS NULL AND rrule='ONCE';";
        q.Parameters.AddWithValue("$title",title.Trim());q.Parameters.AddWithValue("$description",(object?)Blank(description)??DBNull.Value);q.Parameters.AddWithValue("$start",startAtUtc);
        q.Parameters.AddWithValue("$end",(object?)endAtUtc??DBNull.Value);q.Parameters.AddWithValue("$now",now);q.Parameters.AddWithValue("$id",id);
        if(q.ExecuteNonQuery()==0)return null;
        using var update=c.CreateCommand();update.Transaction=tx;update.CommandText="UPDATE reminder_occurrence SET due_at=$due WHERE rule_id=$id AND status='pending';";
        update.Parameters.AddWithValue("$due",startAtUtc);update.Parameters.AddWithValue("$id",id);update.ExecuteNonQuery();
        using var notification=c.CreateCommand();notification.Transaction=tx;notification.CommandText="UPDATE notification SET title=$title,body=$body,due_at=$due WHERE occurrence_id IN (SELECT id FROM reminder_occurrence WHERE rule_id=$id);";
        notification.Parameters.AddWithValue("$title",title.Trim());notification.Parameters.AddWithValue("$body",(object?)Blank(description)??DBNull.Value);notification.Parameters.AddWithValue("$due",startAtUtc);notification.Parameters.AddWithValue("$id",id);notification.ExecuteNonQuery();
        AddHistory(c,tx,id,null,"updated",new{title=title.Trim(),startAtUtc,endAtUtc},now);
        tx.Commit();return Get(id);
    }

    public CalendarReminderRecord? Get(string id)
    {
        using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="SELECT id,title,description,start_at,end_at,source_type,source_id,event_type,created_at,updated_at,deleted_at,rrule,time_zone_id,priority,category,labels_json FROM reminder_rule WHERE id=$id;";
        q.Parameters.AddWithValue("$id",id);using var r=q.ExecuteReader();return r.Read()?ReadRule(r):null;
    }

    public IReadOnlyList<CalendarReminderRecord> ListRules(string? search=null,bool includeDeleted=false)
    {
        using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText="SELECT id,title,description,start_at,end_at,source_type,source_id,event_type,created_at,updated_at,deleted_at,rrule,time_zone_id,priority,category,labels_json FROM reminder_rule WHERE ($all=1 OR deleted_at IS NULL) AND ($s='' OR lower(title||' '||coalesce(description,'')) LIKE '%'||lower($s)||'%') ORDER BY start_at;";
        q.Parameters.AddWithValue("$all",includeDeleted?1:0);q.Parameters.AddWithValue("$s",search?.Trim()??"");using var r=q.ExecuteReader();
        var rows=new List<CalendarReminderRecord>();while(r.Read())rows.Add(ReadRule(r));return rows;
    }

    public bool Archive(string id)
    {
        var now=Now();using var c=factory.Open();using var tx=c.BeginTransaction();
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="UPDATE reminder_rule SET deleted_at=$now,updated_at=$now WHERE id=$id AND deleted_at IS NULL AND source_type IS NULL;";
        q.Parameters.AddWithValue("$now",now);q.Parameters.AddWithValue("$id",id);if(q.ExecuteNonQuery()==0)return false;
        using var occ=c.CreateCommand();occ.Transaction=tx;occ.CommandText="UPDATE reminder_occurrence SET status='completed',completed_at=$now WHERE rule_id=$id AND status IN ('pending','snoozed');";
        occ.Parameters.AddWithValue("$now",now);occ.Parameters.AddWithValue("$id",id);occ.ExecuteNonQuery();AddHistory(c,tx,id,null,"archived",new{archivedAtUtc=now},now);tx.Commit();return true;
    }

    public IReadOnlyList<CalendarEventRecord> ListEvents(long fromUtc,long toUtc,string? status=null)
    {
        if(toUtc<fromUtc)throw new ArgumentException("La fin de période doit suivre le début.");
        using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText="SELECT o.id,r.id,r.title,r.description,COALESCE(o.snoozed_until,o.due_at),o.status,o.snoozed_until,r.source_type,r.source_id,r.event_type,n.id,n.status FROM reminder_occurrence o JOIN reminder_rule r ON r.id=o.rule_id LEFT JOIN notification n ON n.occurrence_id=o.id WHERE r.deleted_at IS NULL AND COALESCE(o.snoozed_until,o.due_at)>=$from AND COALESCE(o.snoozed_until,o.due_at)<=$to AND ($status='' OR o.status=$status) ORDER BY COALESCE(o.snoozed_until,o.due_at),r.title;";
        q.Parameters.AddWithValue("$from",fromUtc);q.Parameters.AddWithValue("$to",toUtc);q.Parameters.AddWithValue("$status",status??"");
        using var r=q.ExecuteReader();var rows=new List<CalendarEventRecord>();while(r.Read())rows.Add(new CalendarEventRecord(r.GetString(0),r.GetString(1),r.GetString(2),N(r,3),r.GetInt64(4),r.GetString(5),r.IsDBNull(6)?null:r.GetInt64(6),N(r,7),N(r,8),N(r,9),N(r,10),N(r,11)));return rows;
    }

    public IReadOnlyList<NotificationRecord> Notifications(bool unreadOnly=false)
    {
        using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText="SELECT id,occurrence_id,title,body,due_at,status,read_at,created_at FROM notification "+(unreadOnly?"WHERE status='unread' ":"")+"ORDER BY due_at DESC,id;";
        using var r=q.ExecuteReader();var rows=new List<NotificationRecord>();while(r.Read())rows.Add(new NotificationRecord(r.GetString(0),r.GetString(1),r.GetString(2),N(r,3),r.GetInt64(4),r.GetString(5),r.IsDBNull(6)?null:r.GetInt64(6),r.GetInt64(7)));return rows;
    }

    public bool MarkRead(string notificationId)
    {
        using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="UPDATE notification SET status='read',read_at=$now WHERE id=$id AND status='unread';";
        q.Parameters.AddWithValue("$now",Now());q.Parameters.AddWithValue("$id",notificationId);return q.ExecuteNonQuery()==1;
    }

    public bool Complete(string occurrenceId)
    {
        var now=Now();using var c=factory.Open();using var tx=c.BeginTransaction();
        using var lookup=c.CreateCommand();lookup.Transaction=tx;lookup.CommandText="SELECT rule_id FROM reminder_occurrence WHERE id=$id;";
        lookup.Parameters.AddWithValue("$id",occurrenceId);var ruleId=lookup.ExecuteScalar() as string;if(ruleId is null)return false;
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="UPDATE reminder_occurrence SET status='completed',completed_at=$now WHERE id=$id AND status IN ('pending','snoozed');";
        q.Parameters.AddWithValue("$now",now);q.Parameters.AddWithValue("$id",occurrenceId);if(q.ExecuteNonQuery()==0)return false;
        using var n=c.CreateCommand();n.Transaction=tx;n.CommandText="UPDATE notification SET status='read',read_at=$now WHERE occurrence_id=$id AND status='unread';";
        n.Parameters.AddWithValue("$now",now);n.Parameters.AddWithValue("$id",occurrenceId);n.ExecuteNonQuery();
        AddHistory(c,tx,ruleId,occurrenceId,"completed",new{completedAtUtc=now},now);tx.Commit();return true;
    }

    public bool Snooze(string occurrenceId,long untilUtc)
    {
        if(untilUtc<=Now())throw new ArgumentOutOfRangeException(nameof(untilUtc),"La nouvelle échéance doit être dans le futur.");
        using var c=factory.Open();using var tx=c.BeginTransaction();
        using var lookup=c.CreateCommand();lookup.Transaction=tx;lookup.CommandText="SELECT rule_id FROM reminder_occurrence WHERE id=$id;";
        lookup.Parameters.AddWithValue("$id",occurrenceId);var ruleId=lookup.ExecuteScalar() as string;if(ruleId is null)return false;
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="UPDATE reminder_occurrence SET status='snoozed',snoozed_until=$until WHERE id=$id AND status IN ('pending','snoozed');";
        q.Parameters.AddWithValue("$until",untilUtc);q.Parameters.AddWithValue("$id",occurrenceId);if(q.ExecuteNonQuery()==0)return false;
        using var n=c.CreateCommand();n.Transaction=tx;n.CommandText="UPDATE notification SET due_at=$until WHERE occurrence_id=$id;";
        n.Parameters.AddWithValue("$until",untilUtc);n.Parameters.AddWithValue("$id",occurrenceId);n.ExecuteNonQuery();
        AddHistory(c,tx,ruleId,occurrenceId,"snoozed",new{snoozedUntilUtc=untilUtc},Now());tx.Commit();return true;
    }

    public bool Dismiss(string occurrenceId)
    {
        var now=Now();using var c=factory.Open();using var tx=c.BeginTransaction();
        using var lookup=c.CreateCommand();lookup.Transaction=tx;lookup.CommandText="SELECT rule_id FROM reminder_occurrence WHERE id=$id;";
        lookup.Parameters.AddWithValue("$id",occurrenceId);var ruleId=lookup.ExecuteScalar() as string;if(ruleId is null)return false;
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="UPDATE reminder_occurrence SET status='dismissed' WHERE id=$id AND status IN ('pending','snoozed');";
        q.Parameters.AddWithValue("$id",occurrenceId);if(q.ExecuteNonQuery()==0)return false;
        using var n=c.CreateCommand();n.Transaction=tx;n.CommandText="UPDATE notification SET status='dismissed',read_at=$now WHERE occurrence_id=$id;";
        n.Parameters.AddWithValue("$now",now);n.Parameters.AddWithValue("$id",occurrenceId);n.ExecuteNonQuery();
        AddHistory(c,tx,ruleId,occurrenceId,"dismissed",new{dismissedAtUtc=now},now);tx.Commit();return true;
    }

    public IReadOnlyList<ReminderHistoryRecord> History(string ruleId)
    {
        using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText="SELECT id,rule_id,occurrence_id,action,details_json,created_at FROM reminder_history WHERE rule_id=$id ORDER BY created_at,id;";
        q.Parameters.AddWithValue("$id",ruleId);using var r=q.ExecuteReader();var rows=new List<ReminderHistoryRecord>();
        while(r.Read())rows.Add(new ReminderHistoryRecord(r.GetString(0),r.GetString(1),N(r,2),r.GetString(3),r.GetString(4),r.GetInt64(5)));
        return rows;
    }

    /// <summary>Idempotently materializes contract, invoice and fleet deadlines within the look-ahead window.</summary>
    public int RefreshBusinessReminders(int lookAheadDays=45)
    {
        if(lookAheadDays is <1 or >365)throw new ArgumentOutOfRangeException(nameof(lookAheadDays));
        var now=Now();var until=now+TimeSpan.FromDays(lookAheadDays).Ticks/TimeSpan.TicksPerMillisecond;
        var candidates=new List<(string Type,string Id,string Event,string Title,string Body,long Due)>();
        using(var c=factory.Open())
        {
            using var q=c.CreateCommand();q.CommandText="SELECT id,coalesce(contract_number,''),title,end_date FROM contract WHERE deleted_at IS NULL AND status='active' AND end_date BETWEEN $from AND $to;";
            q.Parameters.AddWithValue("$from",now-TimeSpan.FromDays(30).Ticks/TimeSpan.TicksPerMillisecond);q.Parameters.AddWithValue("$to",until);
            using var r=q.ExecuteReader();while(r.Read()){var no=r.GetString(1);var title=r.GetString(2);candidates.Add(("contract",r.GetString(0),"expiry","Échéance de contrat "+no,string.IsNullOrWhiteSpace(no)?title:no+" — "+title,r.GetInt64(3)));}
        }
        using(var c=factory.Open())
        {
            using var q=c.CreateCommand();q.CommandText="SELECT id,invoice_number,due_at FROM invoice WHERE deleted_at IS NULL AND invoice_type='invoice' AND status IN ('issued','partial') AND due_at BETWEEN $from AND $to;";
            q.Parameters.AddWithValue("$from",now-TimeSpan.FromDays(30).Ticks/TimeSpan.TicksPerMillisecond);q.Parameters.AddWithValue("$to",until);
            using var r=q.ExecuteReader();while(r.Read()){var no=r.IsDBNull(1)?"":r.GetString(1);candidates.Add(("invoice",r.GetString(0),"due","Échéance de facture "+no,"Une facture arrive à échéance : "+no,r.GetInt64(2)));}
        }
        using(var c=factory.Open())
        {
            using var q=c.CreateCommand();q.CommandText="SELECT id,asset_type,name,maintenance_due,insurance_expiry,inspection_expiry FROM fleet_asset WHERE deleted_at IS NULL AND status<>'retired' AND ((maintenance_due BETWEEN $from AND $to) OR (insurance_expiry BETWEEN $from AND $to) OR (inspection_expiry BETWEEN $from AND $to));";
            q.Parameters.AddWithValue("$from",now-TimeSpan.FromDays(30).Ticks/TimeSpan.TicksPerMillisecond);q.Parameters.AddWithValue("$to",until);
            using var r=q.ExecuteReader();while(r.Read())
            {
                var id=r.GetString(0);var type=r.GetString(1);var name=r.GetString(2);
                if(!r.IsDBNull(3))candidates.Add((type,id,"maintenance","Maintenance — "+name,"Maintenance périodique à planifier",r.GetInt64(3)));
                if(!r.IsDBNull(4))candidates.Add((type,id,"insurance","Assurance — "+name,"Renouvellement d'assurance à prévoir",r.GetInt64(4)));
                if(!r.IsDBNull(5))candidates.Add((type,id,"inspection","Contrôle technique — "+name,"Contrôle technique à renouveler",r.GetInt64(5)));
            }
        }
        var created=0;
        foreach(var item in candidates)if(CreateSystemReminder(item.Type,item.Id,item.Event,item.Title,item.Body,item.Due))created++;
        return created;
    }

    private bool CreateSystemReminder(string type,string sourceId,string eventType,string title,string body,long due)
    {
        var now=Now();using var c=factory.Open();using var tx=c.BeginTransaction();
        using(var check=c.CreateCommand()){check.Transaction=tx;check.CommandText="SELECT count(*) FROM reminder_rule WHERE source_type=$t AND source_id=$id AND event_type=$e;";check.Parameters.AddWithValue("$t",type);check.Parameters.AddWithValue("$id",sourceId);check.Parameters.AddWithValue("$e",eventType);if(Convert.ToInt32(check.ExecuteScalar())>0)return false;}
        var id=Guid.NewGuid().ToString("N");using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText="INSERT INTO reminder_rule(id,title,description,rrule,start_at,created_at,updated_at,source_type,source_id,event_type) VALUES($id,$title,$body,'ONCE',$due,$now,$now,$type,$source,$event);";
        q.Parameters.AddWithValue("$id",id);q.Parameters.AddWithValue("$title",title);q.Parameters.AddWithValue("$body",body);q.Parameters.AddWithValue("$due",due);q.Parameters.AddWithValue("$now",now);q.Parameters.AddWithValue("$type",type);q.Parameters.AddWithValue("$source",sourceId);q.Parameters.AddWithValue("$event",eventType);q.ExecuteNonQuery();
        AddOccurrenceAndNotification(c,tx,id,title,body,due,now);tx.Commit();return true;
    }

    private static bool AddOccurrenceAndNotification(SqliteConnection c,SqliteTransaction tx,string ruleId,string title,string? body,long due,long now)
    {
        var occurrenceId=Guid.NewGuid().ToString("N");using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText="INSERT OR IGNORE INTO reminder_occurrence(id,rule_id,due_at,created_at,occurrence_key) VALUES($id,$rule,$due,$now,$key);";
        q.Parameters.AddWithValue("$id",occurrenceId);q.Parameters.AddWithValue("$rule",ruleId);q.Parameters.AddWithValue("$due",due);q.Parameters.AddWithValue("$now",now);
        q.Parameters.AddWithValue("$key",ruleId+":"+due.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if(q.ExecuteNonQuery()==0)return false;
        using var n=c.CreateCommand();n.Transaction=tx;n.CommandText="INSERT INTO notification(id,occurrence_id,title,body,due_at,status,created_at) VALUES($id,$occ,$title,$body,$due,'unread',$now);";
        n.Parameters.AddWithValue("$id",Guid.NewGuid().ToString("N"));n.Parameters.AddWithValue("$occ",occurrenceId);n.Parameters.AddWithValue("$title",title);n.Parameters.AddWithValue("$body",(object?)Blank(body)??DBNull.Value);n.Parameters.AddWithValue("$due",due);n.Parameters.AddWithValue("$now",now);n.ExecuteNonQuery();
        return true;
    }

    private static void AddHistory(SqliteConnection c,SqliteTransaction tx,string ruleId,string? occurrenceId,string action,object details,long now)
    {
        using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText="INSERT INTO reminder_history(id,rule_id,occurrence_id,action,details_json,created_at) VALUES($id,$rule,$occurrence,$action,$details,$now);";
        q.Parameters.AddWithValue("$id",Guid.NewGuid().ToString("N"));q.Parameters.AddWithValue("$rule",ruleId);
        q.Parameters.AddWithValue("$occurrence",(object?)occurrenceId??DBNull.Value);q.Parameters.AddWithValue("$action",action);
        q.Parameters.AddWithValue("$details",System.Text.Json.JsonSerializer.Serialize(details));q.Parameters.AddWithValue("$now",now);q.ExecuteNonQuery();
    }

    private static void Validate(string title,long start,long? end){if(string.IsNullOrWhiteSpace(title)||title.Trim().Length>200)throw new ArgumentException("Le titre du rappel est obligatoire (200 caractères maximum).",nameof(title));if(end.HasValue&&end.Value<start)throw new ArgumentException("La fin du rappel doit suivre son début.");}
    private static string? Blank(string? x)=>string.IsNullOrWhiteSpace(x)?null:x.Trim();
    private static CalendarReminderRecord ReadRule(SqliteDataReader r)=>new(r.GetString(0),r.GetString(1),N(r,2),r.GetInt64(3),r.IsDBNull(4)?null:r.GetInt64(4),N(r,5),N(r,6),N(r,7),r.GetInt64(8),r.GetInt64(9),r.IsDBNull(10)?null:r.GetInt64(10),r.GetString(11),r.GetString(12),r.GetString(13),N(r,14),r.GetString(15));
}
