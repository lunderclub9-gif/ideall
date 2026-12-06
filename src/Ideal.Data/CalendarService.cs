using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record CalendarEventRecord(string OccurrenceId,string RuleId,string Title,string? Description,long DueAtUtc,string Status,long? SnoozedUntilUtc,string? SourceType,string? SourceId,string? EventType,string? NotificationId,string? NotificationStatus);
public sealed record NotificationRecord(string Id,string OccurrenceId,string Title,string? Body,long DueAtUtc,string Status,long? ReadAtUtc,long CreatedAtUtc);
public sealed record CalendarReminderRecord(string Id,string Title,string? Description,long StartAtUtc,long? EndAtUtc,string? SourceType,string? SourceId,string? EventType,long CreatedAtUtc,long UpdatedAtUtc,long? DeletedAtUtc);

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
        AddOccurrenceAndNotification(c,tx,id,title,description,startAtUtc,now);tx.Commit();return Get(id)!;
    }

    public CalendarReminderRecord? Update(string id,string title,long startAtUtc,string? description=null,long? endAtUtc=null)
    {
        Validate(title,startAtUtc,endAtUtc);var now=Now();using var c=factory.Open();using var tx=c.BeginTransaction();
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="UPDATE reminder_rule SET title=$title,description=$description,start_at=$start,end_at=$end,updated_at=$now WHERE id=$id AND deleted_at IS NULL AND source_type IS NULL;";
        q.Parameters.AddWithValue("$title",title.Trim());q.Parameters.AddWithValue("$description",(object?)Blank(description)??DBNull.Value);q.Parameters.AddWithValue("$start",startAtUtc);
        q.Parameters.AddWithValue("$end",(object?)endAtUtc??DBNull.Value);q.Parameters.AddWithValue("$now",now);q.Parameters.AddWithValue("$id",id);
        if(q.ExecuteNonQuery()==0)return null;
        using var update=c.CreateCommand();update.Transaction=tx;update.CommandText="UPDATE reminder_occurrence SET due_at=$due WHERE rule_id=$id AND status='pending';";
        update.Parameters.AddWithValue("$due",startAtUtc);update.Parameters.AddWithValue("$id",id);update.ExecuteNonQuery();
        using var notification=c.CreateCommand();notification.Transaction=tx;notification.CommandText="UPDATE notification SET title=$title,body=$body,due_at=$due WHERE occurrence_id IN (SELECT id FROM reminder_occurrence WHERE rule_id=$id);";
        notification.Parameters.AddWithValue("$title",title.Trim());notification.Parameters.AddWithValue("$body",(object?)Blank(description)??DBNull.Value);notification.Parameters.AddWithValue("$due",startAtUtc);notification.Parameters.AddWithValue("$id",id);notification.ExecuteNonQuery();
        tx.Commit();return Get(id);
    }

    public CalendarReminderRecord? Get(string id)
    {
        using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="SELECT id,title,description,start_at,end_at,source_type,source_id,event_type,created_at,updated_at,deleted_at FROM reminder_rule WHERE id=$id;";
        q.Parameters.AddWithValue("$id",id);using var r=q.ExecuteReader();return r.Read()?ReadRule(r):null;
    }

    public IReadOnlyList<CalendarReminderRecord> ListRules(string? search=null,bool includeDeleted=false)
    {
        using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText="SELECT id,title,description,start_at,end_at,source_type,source_id,event_type,created_at,updated_at,deleted_at FROM reminder_rule WHERE ($all=1 OR deleted_at IS NULL) AND ($s='' OR lower(title||' '||coalesce(description,'')) LIKE '%'||lower($s)||'%') ORDER BY start_at;";
        q.Parameters.AddWithValue("$all",includeDeleted?1:0);q.Parameters.AddWithValue("$s",search?.Trim()??"");using var r=q.ExecuteReader();
        var rows=new List<CalendarReminderRecord>();while(r.Read())rows.Add(ReadRule(r));return rows;
    }

    public bool Archive(string id)
    {
        var now=Now();using var c=factory.Open();using var tx=c.BeginTransaction();
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="UPDATE reminder_rule SET deleted_at=$now,updated_at=$now WHERE id=$id AND deleted_at IS NULL AND source_type IS NULL;";
        q.Parameters.AddWithValue("$now",now);q.Parameters.AddWithValue("$id",id);if(q.ExecuteNonQuery()==0)return false;
        using var occ=c.CreateCommand();occ.Transaction=tx;occ.CommandText="UPDATE reminder_occurrence SET status='completed',completed_at=$now WHERE rule_id=$id AND status IN ('pending','snoozed');";
        occ.Parameters.AddWithValue("$now",now);occ.Parameters.AddWithValue("$id",id);occ.ExecuteNonQuery();tx.Commit();return true;
    }

    public IReadOnlyList<CalendarEventRecord> ListEvents(long fromUtc,long toUtc,string? status=null)
    {
        if(toUtc<fromUtc)throw new ArgumentException("La fin de p\u00E9riode doit suivre le d\u00E9but.");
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
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="UPDATE reminder_occurrence SET status='completed',completed_at=$now WHERE id=$id AND status IN ('pending','snoozed');";
        q.Parameters.AddWithValue("$now",now);q.Parameters.AddWithValue("$id",occurrenceId);if(q.ExecuteNonQuery()==0)return false;
        using var n=c.CreateCommand();n.Transaction=tx;n.CommandText="UPDATE notification SET status='read',read_at=$now WHERE occurrence_id=$id AND status='unread';";
        n.Parameters.AddWithValue("$now",now);n.Parameters.AddWithValue("$id",occurrenceId);n.ExecuteNonQuery();tx.Commit();return true;
    }

    public bool Snooze(string occurrenceId,long untilUtc)
    {
        if(untilUtc<=Now())throw new ArgumentOutOfRangeException(nameof(untilUtc),"La nouvelle \u00E9ch\u00E9ance doit \u00EAtre dans le futur.");
        using var c=factory.Open();using var tx=c.BeginTransaction();
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="UPDATE reminder_occurrence SET status='snoozed',snoozed_until=$until WHERE id=$id AND status IN ('pending','snoozed');";
        q.Parameters.AddWithValue("$until",untilUtc);q.Parameters.AddWithValue("$id",occurrenceId);if(q.ExecuteNonQuery()==0)return false;
        using var n=c.CreateCommand();n.Transaction=tx;n.CommandText="UPDATE notification SET due_at=$until WHERE occurrence_id=$id;";
        n.Parameters.AddWithValue("$until",untilUtc);n.Parameters.AddWithValue("$id",occurrenceId);n.ExecuteNonQuery();tx.Commit();return true;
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
            using var r=q.ExecuteReader();while(r.Read()){var no=r.GetString(1);var title=r.GetString(2);candidates.Add(("contract",r.GetString(0),"expiry","\u00C9ch\u00E9ance de contrat "+no,string.IsNullOrWhiteSpace(no)?title:no+" — "+title,r.GetInt64(3)));}
        }
        using(var c=factory.Open())
        {
            using var q=c.CreateCommand();q.CommandText="SELECT id,invoice_number,due_at FROM invoice WHERE deleted_at IS NULL AND invoice_type='invoice' AND status IN ('issued','partial') AND due_at BETWEEN $from AND $to;";
            q.Parameters.AddWithValue("$from",now-TimeSpan.FromDays(30).Ticks/TimeSpan.TicksPerMillisecond);q.Parameters.AddWithValue("$to",until);
            using var r=q.ExecuteReader();while(r.Read()){var no=r.IsDBNull(1)?"":r.GetString(1);candidates.Add(("invoice",r.GetString(0),"due","\u00C9ch\u00E9ance de facture "+no,"Une facture arrive \u00E0 \u00E9ch\u00E9ance : "+no,r.GetInt64(2)));}
        }
        using(var c=factory.Open())
        {
            using var q=c.CreateCommand();q.CommandText="SELECT id,asset_type,name,maintenance_due,insurance_expiry,inspection_expiry FROM fleet_asset WHERE deleted_at IS NULL AND status<>'retired' AND ((maintenance_due BETWEEN $from AND $to) OR (insurance_expiry BETWEEN $from AND $to) OR (inspection_expiry BETWEEN $from AND $to));";
            q.Parameters.AddWithValue("$from",now-TimeSpan.FromDays(30).Ticks/TimeSpan.TicksPerMillisecond);q.Parameters.AddWithValue("$to",until);
            using var r=q.ExecuteReader();while(r.Read())
            {
                var id=r.GetString(0);var type=r.GetString(1);var name=r.GetString(2);
                if(!r.IsDBNull(3))candidates.Add((type,id,"maintenance","Maintenance — "+name,"Maintenance p\u00E9riodique \u00E0 planifier",r.GetInt64(3)));
                if(!r.IsDBNull(4))candidates.Add((type,id,"insurance","Assurance — "+name,"Renouvellement d'assurance \u00E0 pr\u00E9voir",r.GetInt64(4)));
                if(!r.IsDBNull(5))candidates.Add((type,id,"inspection","Contr\u00F4le technique — "+name,"Contr\u00F4le technique \u00E0 renouveler",r.GetInt64(5)));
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

    private static void AddOccurrenceAndNotification(SqliteConnection c,SqliteTransaction tx,string ruleId,string title,string? body,long due,long now)
    {
        var occurrenceId=Guid.NewGuid().ToString("N");using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText="INSERT INTO reminder_occurrence(id,rule_id,due_at,created_at) VALUES($id,$rule,$due,$now);";
        q.Parameters.AddWithValue("$id",occurrenceId);q.Parameters.AddWithValue("$rule",ruleId);q.Parameters.AddWithValue("$due",due);q.Parameters.AddWithValue("$now",now);q.ExecuteNonQuery();
        using var n=c.CreateCommand();n.Transaction=tx;n.CommandText="INSERT INTO notification(id,occurrence_id,title,body,due_at,status,created_at) VALUES($id,$occ,$title,$body,$due,'unread',$now);";
        n.Parameters.AddWithValue("$id",Guid.NewGuid().ToString("N"));n.Parameters.AddWithValue("$occ",occurrenceId);n.Parameters.AddWithValue("$title",title);n.Parameters.AddWithValue("$body",(object?)Blank(body)??DBNull.Value);n.Parameters.AddWithValue("$due",due);n.Parameters.AddWithValue("$now",now);n.ExecuteNonQuery();
    }

    private static void Validate(string title,long start,long? end){if(string.IsNullOrWhiteSpace(title)||title.Trim().Length>200)throw new ArgumentException("Le titre du rappel est obligatoire (200 caract\u00E8res maximum).",nameof(title));if(end.HasValue&&end.Value<start)throw new ArgumentException("La fin du rappel doit suivre son d\u00E9but.");}
    private static string? Blank(string? x)=>string.IsNullOrWhiteSpace(x)?null:x.Trim();
    private static CalendarReminderRecord ReadRule(SqliteDataReader r)=>new(r.GetString(0),r.GetString(1),N(r,2),r.GetInt64(3),r.IsDBNull(4)?null:r.GetInt64(4),N(r,5),N(r,6),N(r,7),r.GetInt64(8),r.GetInt64(9),r.IsDBNull(10)?null:r.GetInt64(10));
}
