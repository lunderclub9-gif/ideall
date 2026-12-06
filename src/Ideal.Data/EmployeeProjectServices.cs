namespace Ideal.Data;

public sealed record EmployeeRecord(string Id,string FirstName,string LastName,string? JobTitle,string? Email,string? Phone,string? Address,string? EmergencyName,string? EmergencyPhone,string? BankDetails,string? InsuranceDetails,string? PhotoBlobId,string Status,string? Notes,long CreatedAtUtc,long UpdatedAtUtc,long? DeletedAtUtc);
public sealed record ConstructionSiteRecord(string Id,string Name,string? Address,string? City,string? PostalCode,double? Latitude,double? Longitude,string? Notes,string Status,int Progress,long CreatedAtUtc,long UpdatedAtUtc,long? DeletedAtUtc);
public sealed record ProjectRecord(string Id,string Name,string? ClientId,string? SiteId,string? ManagerEmployeeId,long? StartDateUtc,long? EndDateUtc,double? Budget,string? Currency,string Status,int Progress,string? Notes,long CreatedAtUtc,long UpdatedAtUtc,long? DeletedAtUtc);
public sealed record ProjectTeamMemberRecord(string ProjectId,string EmployeeId,string? Role,bool IsLeader);

public sealed class EmployeeService(DatabaseFactory factory)
{
    public EmployeeRecord Create(string firstName,string lastName,string? jobTitle=null,string? email=null,string? phone=null,string? address=null,string? emergencyName=null,string? emergencyPhone=null,string? bankDetails=null,string? insuranceDetails=null,string? photoBlobId=null,string status="active",string? notes=null)
    { ValidatePerson(firstName,lastName); ValidateEmail(email); ValidateStatus(status); var id=Guid.NewGuid().ToString("N"); var now=Now(); using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="INSERT INTO employee(id,first_name,last_name,job_title,email,phone,address,emergency_name,emergency_phone,bank_details,insurance_details,photo_blob_id,status,notes,created_at,updated_at) VALUES($id,$fn,$ln,$jt,$e,$p,$a,$en,$ep,$b,$i,$pb,$s,$n,$now,$now);"; Add(cmd,id,firstName,lastName,jobTitle,email,phone,address,emergencyName,emergencyPhone,bankDetails,insuranceDetails,photoBlobId,status,notes,now); cmd.ExecuteNonQuery(); return Get(id)!; }
    public EmployeeRecord? Update(string id,string firstName,string lastName,string? jobTitle=null,string? email=null,string? phone=null,string? address=null,string? emergencyName=null,string? emergencyPhone=null,string? bankDetails=null,string? insuranceDetails=null,string? photoBlobId=null,string status="active",string? notes=null)
    { ValidatePerson(firstName,lastName); ValidateEmail(email); ValidateStatus(status); var now=Now(); using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="UPDATE employee SET first_name=$fn,last_name=$ln,job_title=$jt,email=$e,phone=$p,address=$a,emergency_name=$en,emergency_phone=$ep,bank_details=$b,insurance_details=$i,photo_blob_id=$pb,status=$s,notes=$n,updated_at=$now WHERE id=$id AND deleted_at IS NULL;"; Add(cmd,id,firstName,lastName,jobTitle,email,phone,address,emergencyName,emergencyPhone,bankDetails,insuranceDetails,photoBlobId,status,notes,now); return cmd.ExecuteNonQuery()==0?null:Get(id); }
    public EmployeeRecord? Get(string id) { using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="SELECT id,first_name,last_name,job_title,email,phone,address,emergency_name,emergency_phone,bank_details,insurance_details,photo_blob_id,status,notes,created_at,updated_at,deleted_at FROM employee WHERE id=$id;"; cmd.Parameters.AddWithValue("$id",id); using var r=cmd.ExecuteReader(); return r.Read()?Read(r):null; }
    public IReadOnlyList<EmployeeRecord> List(string? search=null,string? status=null,bool includeDeleted=false) { using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="SELECT id,first_name,last_name,job_title,email,phone,address,emergency_name,emergency_phone,bank_details,insurance_details,photo_blob_id,status,notes,created_at,updated_at,deleted_at FROM employee WHERE ($all=1 OR deleted_at IS NULL) AND ($q='' OR lower(first_name||' '||last_name||' '||coalesce(email,'')) LIKE '%'||lower($q)||'%') AND ($s='' OR status=$s) ORDER BY last_name,first_name;"; cmd.Parameters.AddWithValue("$all",includeDeleted?1:0); cmd.Parameters.AddWithValue("$q",search?.Trim()??""); cmd.Parameters.AddWithValue("$s",status?.Trim()??""); var list=new List<EmployeeRecord>(); using var r=cmd.ExecuteReader(); while(r.Read())list.Add(Read(r)); return list; }
    public bool Archive(string id) { using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="UPDATE employee SET deleted_at=$t,updated_at=$t,status='archived' WHERE id=$id AND deleted_at IS NULL;"; cmd.Parameters.AddWithValue("$t",Now()); cmd.Parameters.AddWithValue("$id",id); return cmd.ExecuteNonQuery()>0; }
    private static EmployeeRecord Read(Microsoft.Data.Sqlite.SqliteDataReader r)=>new(r.GetString(0),r.GetString(1),r.GetString(2),N(r,3),N(r,4),N(r,5),N(r,6),N(r,7),N(r,8),N(r,9),N(r,10),N(r,11),r.GetString(12),N(r,13),r.GetInt64(14),r.GetInt64(15),r.IsDBNull(16)?null:r.GetInt64(16));
    private static string? N(Microsoft.Data.Sqlite.SqliteDataReader r,int i)=>r.IsDBNull(i)?null:r.GetString(i); private static long Now()=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static void ValidatePerson(string f,string l)
    {
        if (string.IsNullOrWhiteSpace(f) || string.IsNullOrWhiteSpace(l))
            throw new ArgumentException("Le pr\u00E9nom et le nom de l'employ\u00E9 sont obligatoires.");
        if (f.Trim().Length > 100 || l.Trim().Length > 100)
            throw new ArgumentException("Le pr\u00E9nom et le nom ne peuvent pas d\u00E9passer 100 caract\u00E8res.");
    }
    private static void ValidateEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return;
        if (email.Length > 254 || !email.Contains('@') || !System.Net.Mail.MailAddress.TryCreate(email.Trim(), out var parsed) ||
            !string.Equals(parsed.Address, email.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Adresse e-mail invalide.");
    }
    private static void ValidateStatus(string s){if(s is not("active" or "inactive" or "leave" or "archived"))throw new ArgumentException("Statut d'employ\u00E9 invalide.");}
    private static void Add(Microsoft.Data.Sqlite.SqliteCommand c,string id,string f,string l,string? jt,string? e,string? p,string? a,string? en,string? ep,string? b,string? i,string? pb,string s,string? n,long now){c.Parameters.AddWithValue("$id",id);c.Parameters.AddWithValue("$fn",f.Trim());c.Parameters.AddWithValue("$ln",l.Trim());c.Parameters.AddWithValue("$jt",(object?)jt??DBNull.Value);c.Parameters.AddWithValue("$e",(object?)e??DBNull.Value);c.Parameters.AddWithValue("$p",(object?)p??DBNull.Value);c.Parameters.AddWithValue("$a",(object?)a??DBNull.Value);c.Parameters.AddWithValue("$en",(object?)en??DBNull.Value);c.Parameters.AddWithValue("$ep",(object?)ep??DBNull.Value);c.Parameters.AddWithValue("$b",(object?)b??DBNull.Value);c.Parameters.AddWithValue("$i",(object?)i??DBNull.Value);c.Parameters.AddWithValue("$pb",(object?)pb??DBNull.Value);c.Parameters.AddWithValue("$s",s);c.Parameters.AddWithValue("$n",(object?)n??DBNull.Value);c.Parameters.AddWithValue("$now",now);}
}

public sealed class ConstructionSiteService(DatabaseFactory factory)
{
    public ConstructionSiteRecord Create(string name,string? address=null,string? city=null,string? postalCode=null,double? latitude=null,double? longitude=null,string? notes=null,string status="active",int progress=0){ValidateSite(name,latitude,longitude,status,progress);var id=Guid.NewGuid().ToString("N");var t=Now();using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO construction_site(id,name,address,city,postal_code,latitude,longitude,notes,status,progress,created_at,updated_at) VALUES($id,$n,$a,$c,$p,$la,$lo,$no,$s,$pr,$t,$t);";Add(q,id,name,address,city,postalCode,latitude,longitude,notes,status,progress,t);q.ExecuteNonQuery();return Get(id)!;}
    public ConstructionSiteRecord? Update(string id,string name,string? address=null,string? city=null,string? postalCode=null,double? latitude=null,double? longitude=null,string? notes=null,string status="active",int progress=0){ValidateSite(name,latitude,longitude,status,progress);using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="UPDATE construction_site SET name=$n,address=$a,city=$c,postal_code=$p,latitude=$la,longitude=$lo,notes=$no,status=$s,progress=$pr,updated_at=$t WHERE id=$id AND deleted_at IS NULL;";Add(q,id,name,address,city,postalCode,latitude,longitude,notes,status,progress,Now());return q.ExecuteNonQuery()==0?null:Get(id);}
    public ConstructionSiteRecord? Get(string id){using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="SELECT id,name,address,city,postal_code,latitude,longitude,notes,status,progress,created_at,updated_at,deleted_at FROM construction_site WHERE id=$id;";q.Parameters.AddWithValue("$id",id);using var r=q.ExecuteReader();return r.Read()?Read(r):null;}
    public IReadOnlyList<ConstructionSiteRecord> List(string? search=null,bool includeDeleted=false,string? status=null){using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="SELECT id,name,address,city,postal_code,latitude,longitude,notes,status,progress,created_at,updated_at,deleted_at FROM construction_site WHERE ($all=1 OR deleted_at IS NULL) AND ($s='' OR lower(name||' '||coalesce(city,'')) LIKE '%'||lower($s)||'%') AND ($status='' OR status=$status) ORDER BY name;";q.Parameters.AddWithValue("$all",includeDeleted?1:0);q.Parameters.AddWithValue("$s",search?.Trim()??"");q.Parameters.AddWithValue("$status",status?.Trim()??"");var x=new List<ConstructionSiteRecord>();using var r=q.ExecuteReader();while(r.Read())x.Add(Read(r));return x;}
    public bool Archive(string id){using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="UPDATE construction_site SET deleted_at=$t,updated_at=$t WHERE id=$id AND deleted_at IS NULL;";q.Parameters.AddWithValue("$t",Now());q.Parameters.AddWithValue("$id",id);return q.ExecuteNonQuery()>0;}
    private static void ValidateSite(string name,double? latitude,double? longitude,string status,int progress)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Le nom du chantier est obligatoire.");
        if (name.Trim().Length > 180) throw new ArgumentException("Le nom du chantier est trop long.");
        if (latitude.HasValue != longitude.HasValue) throw new ArgumentException("La latitude et la longitude doivent \u00EAtre renseign\u00E9es ensemble.");
        if (latitude is < -90 or > 90 || longitude is < -180 or > 180) throw new ArgumentOutOfRangeException(nameof(latitude), "Coordonn\u00E9es g\u00E9ographiques invalides.");
        if (status is not ("planned" or "active" or "paused" or "completed")) throw new ArgumentException("Invalid construction-site status.");
        if (progress is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(progress), "Progress must be between 0 and 100.");
    }
    private static ConstructionSiteRecord Read(Microsoft.Data.Sqlite.SqliteDataReader r)=>new(r.GetString(0),r.GetString(1),N(r,2),N(r,3),N(r,4),r.IsDBNull(5)?null:r.GetDouble(5),r.IsDBNull(6)?null:r.GetDouble(6),N(r,7),r.GetString(8),r.GetInt32(9),r.GetInt64(10),r.GetInt64(11),r.IsDBNull(12)?null:r.GetInt64(12));private static string? N(Microsoft.Data.Sqlite.SqliteDataReader r,int i)=>r.IsDBNull(i)?null:r.GetString(i);private static long Now()=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();private static void Add(Microsoft.Data.Sqlite.SqliteCommand q,string id,string n,string? a,string? c,string? p,double? la,double? lo,string? no,string status,int progress,long t){q.Parameters.AddWithValue("$id",id);q.Parameters.AddWithValue("$n",n.Trim());q.Parameters.AddWithValue("$a",(object?)a??DBNull.Value);q.Parameters.AddWithValue("$c",(object?)c??DBNull.Value);q.Parameters.AddWithValue("$p",(object?)p??DBNull.Value);q.Parameters.AddWithValue("$la",(object?)la??DBNull.Value);q.Parameters.AddWithValue("$lo",(object?)lo??DBNull.Value);q.Parameters.AddWithValue("$no",(object?)no??DBNull.Value);q.Parameters.AddWithValue("$s",status);q.Parameters.AddWithValue("$pr",progress);q.Parameters.AddWithValue("$t",t);}
}

public sealed class ProjectService(DatabaseFactory factory)
{
    public ProjectRecord Create(string name,string? clientId=null,string? siteId=null,string? managerEmployeeId=null,long? startDateUtc=null,long? endDateUtc=null,double? budget=null,string? currency=null,string status="planned",int progress=0,string? notes=null){Validate(name,status,progress,startDateUtc,endDateUtc,budget,currency);var id=Guid.NewGuid().ToString("N");var t=Now();using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO project(id,name,client_id,site_id,manager_employee_id,start_date,end_date,budget,currency,status,progress,notes,created_at,updated_at) VALUES($id,$n,$cl,$si,$m,$sd,$ed,$b,$cu,$s,$pr,$no,$t,$t);";Add(q,id,name,clientId,siteId,managerEmployeeId,startDateUtc,endDateUtc,budget,currency,status,progress,notes,t);q.ExecuteNonQuery();return Get(id)!;}
    public ProjectRecord? Update(string id,string name,string? clientId=null,string? siteId=null,string? managerEmployeeId=null,long? startDateUtc=null,long? endDateUtc=null,double? budget=null,string? currency=null,string status="planned",int progress=0,string? notes=null){Validate(name,status,progress,startDateUtc,endDateUtc,budget,currency);using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="UPDATE project SET name=$n,client_id=$cl,site_id=$si,manager_employee_id=$m,start_date=$sd,end_date=$ed,budget=$b,currency=$cu,status=$s,progress=$pr,notes=$no,updated_at=$t WHERE id=$id AND deleted_at IS NULL;";Add(q,id,name,clientId,siteId,managerEmployeeId,startDateUtc,endDateUtc,budget,currency,status,progress,notes,Now());return q.ExecuteNonQuery()==0?null:Get(id);}
    public ProjectRecord? Get(string id){using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="SELECT id,name,client_id,site_id,manager_employee_id,start_date,end_date,budget,currency,status,progress,notes,created_at,updated_at,deleted_at FROM project WHERE id=$id;";q.Parameters.AddWithValue("$id",id);using var r=q.ExecuteReader();return r.Read()?Read(r):null;}
    public IReadOnlyList<ProjectRecord> List(string? search=null,string? status=null,bool includeDeleted=false){using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="SELECT id,name,client_id,site_id,manager_employee_id,start_date,end_date,budget,currency,status,progress,notes,created_at,updated_at,deleted_at FROM project WHERE ($all=1 OR deleted_at IS NULL) AND ($q='' OR lower(name||' '||coalesce(notes,'')) LIKE '%'||lower($q)||'%') AND ($s='' OR status=$s) ORDER BY updated_at DESC,name;";q.Parameters.AddWithValue("$all",includeDeleted?1:0);q.Parameters.AddWithValue("$q",search?.Trim()??"");q.Parameters.AddWithValue("$s",status?.Trim()??"");var x=new List<ProjectRecord>();using var r=q.ExecuteReader();while(r.Read())x.Add(Read(r));return x;}
    public bool Archive(string id){using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="UPDATE project SET deleted_at=$t,updated_at=$t,status='archived' WHERE id=$id AND deleted_at IS NULL;";q.Parameters.AddWithValue("$t",Now());q.Parameters.AddWithValue("$id",id);return q.ExecuteNonQuery()>0;}
    public void SetTeam(string projectId,IEnumerable<(string EmployeeId,string? Role,bool IsLeader)> members)
    {
        if (string.IsNullOrWhiteSpace(projectId)) throw new ArgumentException("Le projet est obligatoire.", nameof(projectId));
        ArgumentNullException.ThrowIfNull(members);
        var rows = members.ToArray();
        if (rows.Select(x => x.EmployeeId).Distinct(StringComparer.Ordinal).Count() != rows.Length)
            throw new ArgumentException("Un employ\u00E9 ne peut appara\u00EEtre qu'une seule fois dans l'\u00E9quipe.", nameof(members));
        if (rows.Length > 0 && rows.Count(x => x.IsLeader) != 1)
            throw new ArgumentException("Une \u00E9quipe doit avoir exactement un chef d'\u00E9quipe.", nameof(members));
        if (rows.Any(x => string.IsNullOrWhiteSpace(x.EmployeeId)))
            throw new ArgumentException("Chaque membre doit \u00EAtre un employ\u00E9 valide.", nameof(members));

        using var c = factory.Open();
        using var tx = c.BeginTransaction();
        using (var project = c.CreateCommand())
        {
            project.Transaction = tx;
            project.CommandText = "SELECT count(*) FROM project WHERE id=$p AND deleted_at IS NULL;";
            project.Parameters.AddWithValue("$p", projectId);
            if (Convert.ToInt64(project.ExecuteScalar()) != 1)
                throw new KeyNotFoundException("Projet introuvable ou archiv\u00E9.");
        }
        foreach (var member in rows)
        {
            using var employee = c.CreateCommand();
            employee.Transaction = tx;
            employee.CommandText = "SELECT count(*) FROM employee WHERE id=$e AND deleted_at IS NULL AND status='active';";
            employee.Parameters.AddWithValue("$e", member.EmployeeId);
            if (Convert.ToInt64(employee.ExecuteScalar()) != 1)
                throw new ArgumentException("Chaque membre de l'\u00E9quipe doit \u00EAtre un employ\u00E9 actif.");
        }
        using (var delete = c.CreateCommand())
        {
            delete.Transaction = tx;
            delete.CommandText = "DELETE FROM project_team WHERE project_id=$p;";
            delete.Parameters.AddWithValue("$p", projectId);
            delete.ExecuteNonQuery();
        }
        foreach (var member in rows)
        {
            using var insert = c.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = "INSERT INTO project_team(project_id,employee_id,role,is_leader) VALUES($p,$e,$r,$l);";
            insert.Parameters.AddWithValue("$p", projectId);
            insert.Parameters.AddWithValue("$e", member.EmployeeId);
            insert.Parameters.AddWithValue("$r", string.IsNullOrWhiteSpace(member.Role) ? DBNull.Value : member.Role.Trim());
            insert.Parameters.AddWithValue("$l", member.IsLeader ? 1 : 0);
            insert.ExecuteNonQuery();
        }
        tx.Commit();
    }
    public IReadOnlyList<ProjectTeamMemberRecord> Team(string projectId){using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="SELECT project_id,employee_id,role,is_leader FROM project_team WHERE project_id=$p ORDER BY is_leader DESC,employee_id;";q.Parameters.AddWithValue("$p",projectId);using var r=q.ExecuteReader();var x=new List<ProjectTeamMemberRecord>();while(r.Read())x.Add(new(r.GetString(0),r.GetString(1),r.IsDBNull(2)?null:r.GetString(2),r.GetInt32(3)!=0));return x;}
    private static ProjectRecord Read(Microsoft.Data.Sqlite.SqliteDataReader r)=>new(r.GetString(0),r.GetString(1),N(r,2),N(r,3),N(r,4),I(r,5),I(r,6),r.IsDBNull(7)?null:r.GetDouble(7),N(r,8),r.GetString(9),r.GetInt32(10),N(r,11),r.GetInt64(12),r.GetInt64(13),r.IsDBNull(14)?null:r.GetInt64(14));private static string? N(Microsoft.Data.Sqlite.SqliteDataReader r,int i)=>r.IsDBNull(i)?null:r.GetString(i);private static long? I(Microsoft.Data.Sqlite.SqliteDataReader r,int i)=>r.IsDBNull(i)?null:r.GetInt64(i);private static long Now()=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static void Validate(string n,string s,int p,long? start,long? end,double? budget,string? currency)
    {
        if (string.IsNullOrWhiteSpace(n)) throw new ArgumentException("Le nom du projet est obligatoire.");
        if (n.Trim().Length > 180) throw new ArgumentException("Le nom du projet est trop long.");
        if (p < 0 || p > 100) throw new ArgumentOutOfRangeException(nameof(p), "La progression doit \u00EAtre comprise entre 0 et 100.");
        if (start.HasValue && end.HasValue && end < start) throw new ArgumentException("La date de fin doit \u00EAtre post\u00E9rieure au d\u00E9but.");
        if (budget is < 0 || (budget.HasValue && !double.IsFinite(budget.Value))) throw new ArgumentOutOfRangeException(nameof(budget), "Le budget doit \u00EAtre un montant positif ou nul.");
        if (!string.IsNullOrWhiteSpace(currency) && (currency.Trim().Length != 3 || !currency.Trim().All(char.IsLetter)))
            throw new ArgumentException("La devise doit \u00EAtre un code de trois lettres (ex. DZD).");
        if (s is not ("planned" or "active" or "paused" or "completed" or "archived")) throw new ArgumentException("Statut de projet invalide.");
    }
    private static void Add(Microsoft.Data.Sqlite.SqliteCommand q,string id,string n,string? cl,string? si,string? m,long? sd,long? ed,double? b,string? cu,string s,int p,string? no,long t){q.Parameters.AddWithValue("$id",id);q.Parameters.AddWithValue("$n",n.Trim());q.Parameters.AddWithValue("$cl",(object?)cl??DBNull.Value);q.Parameters.AddWithValue("$si",(object?)si??DBNull.Value);q.Parameters.AddWithValue("$m",(object?)m??DBNull.Value);q.Parameters.AddWithValue("$sd",(object?)sd??DBNull.Value);q.Parameters.AddWithValue("$ed",(object?)ed??DBNull.Value);q.Parameters.AddWithValue("$b",(object?)b??DBNull.Value);q.Parameters.AddWithValue("$cu",(object?)cu??DBNull.Value);q.Parameters.AddWithValue("$s",s);q.Parameters.AddWithValue("$pr",p);q.Parameters.AddWithValue("$no",(object?)no??DBNull.Value);q.Parameters.AddWithValue("$t",t);}
}
