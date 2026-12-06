using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record ClientRecord(string Id, string Name, string? Email, string? Phone, string? Address, string? Notes, long CreatedAtUtc, long UpdatedAtUtc, long? DeletedAtUtc);
public sealed record SupplierRecord(string Id, string Name, string? Email, string? Phone, string? Address, string? Notes, long CreatedAtUtc, long UpdatedAtUtc, long? DeletedAtUtc);
public sealed record InvoiceRecord(string Id,string? Number,string? ClientId,string? SupplierId,string Status,double Amount,string? Currency,long? IssuedAtUtc,long? DueAtUtc,long? PaidAtUtc,string? Notes,long CreatedAtUtc,long UpdatedAtUtc,long? DeletedAtUtc);
public sealed record VehicleRecord(string Id,string? ClientId,string Plate,string? Make,string? Model,int? Year,long? InsuranceExpiryUtc,long? InspectionExpiryUtc,string? Notes,long CreatedAtUtc,long UpdatedAtUtc,long? DeletedAtUtc);
public sealed class ClientService(DatabaseFactory factory)
{
    public ClientRecord Create(string name, string? email = null, string? phone = null, string? address = null, string? notes = null)
    {
        ValidateName(name, "client"); name = name.Trim();
        var id = Guid.NewGuid().ToString("N"); var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using var c = factory.Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO client(id,name,email,phone,address,notes,created_at,updated_at) VALUES($id,$n,$e,$p,$a,$nt,$now,$now);";
        cmd.Parameters.AddWithValue("$id", id); cmd.Parameters.AddWithValue("$n", name); cmd.Parameters.AddWithValue("$e", (object?)email ?? DBNull.Value); cmd.Parameters.AddWithValue("$p", (object?)phone ?? DBNull.Value); cmd.Parameters.AddWithValue("$a", (object?)address ?? DBNull.Value); cmd.Parameters.AddWithValue("$nt", (object?)notes ?? DBNull.Value); cmd.Parameters.AddWithValue("$now", now); cmd.ExecuteNonQuery();
        return new ClientRecord(id, name, email, phone, address, notes, now, now, null);
    }
    public ClientRecord? Update(string id, string name, string? email=null, string? phone=null, string? address=null, string? notes=null)
    {
        ValidateName(name, "client"); var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="UPDATE client SET name=$n,email=$e,phone=$p,address=$a,notes=$nt,updated_at=$now WHERE id=$id AND deleted_at IS NULL;"; Add(cmd,id,name.Trim(),email,phone,address,notes,now); if(cmd.ExecuteNonQuery()==0)return null; return List().FirstOrDefault(x=>x.Id==id);
    }
    public IReadOnlyList<ClientRecord> List(bool includeDeleted = false)
    {
        using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="SELECT id,name,email,phone,address,notes,created_at,updated_at,deleted_at FROM client "+(includeDeleted?"":"WHERE deleted_at IS NULL ")+"ORDER BY name;"; var list=new List<ClientRecord>(); using var r=cmd.ExecuteReader(); while(r.Read()) list.Add(new ClientRecord(r.GetString(0),r.GetString(1),r.IsDBNull(2)?null:r.GetString(2),r.IsDBNull(3)?null:r.GetString(3),r.IsDBNull(4)?null:r.GetString(4),r.IsDBNull(5)?null:r.GetString(5),r.GetInt64(6),r.GetInt64(7),r.IsDBNull(8)?null:r.GetInt64(8))); return list;
    }
    public bool SoftDelete(string id) { using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="UPDATE client SET deleted_at=$now,updated_at=$now WHERE id=$id AND deleted_at IS NULL;"; cmd.Parameters.AddWithValue("$now",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); cmd.Parameters.AddWithValue("$id",id); return cmd.ExecuteNonQuery()>0; }
    private static void ValidateName(string name,string kind) { if(string.IsNullOrWhiteSpace(name)) throw new ArgumentException($"Le nom du {kind} est obligatoire.",nameof(name)); }
    private static void Add(Microsoft.Data.Sqlite.SqliteCommand c,string id,string name,string? email,string? phone,string? address,string? notes,long now) { c.Parameters.AddWithValue("$id",id); c.Parameters.AddWithValue("$n",name); c.Parameters.AddWithValue("$e",(object?)email??DBNull.Value); c.Parameters.AddWithValue("$p",(object?)phone??DBNull.Value); c.Parameters.AddWithValue("$a",(object?)address??DBNull.Value); c.Parameters.AddWithValue("$nt",(object?)notes??DBNull.Value); c.Parameters.AddWithValue("$now",now); }
}

public sealed class SupplierService(DatabaseFactory factory)
{
    public SupplierRecord Create(string name,string? email=null,string? phone=null,string? address=null,string? notes=null)
    {
        if(string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Le nom du fournisseur est obligatoire.",nameof(name)); name=name.Trim(); var id=Guid.NewGuid().ToString("N"); var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="INSERT INTO supplier(id,name,email,phone,address,notes,created_at,updated_at) VALUES($id,$n,$e,$p,$a,$nt,$now,$now);"; cmd.Parameters.AddWithValue("$id",id); cmd.Parameters.AddWithValue("$n",name); cmd.Parameters.AddWithValue("$e",(object?)email??DBNull.Value); cmd.Parameters.AddWithValue("$p",(object?)phone??DBNull.Value); cmd.Parameters.AddWithValue("$a",(object?)address??DBNull.Value); cmd.Parameters.AddWithValue("$nt",(object?)notes??DBNull.Value); cmd.Parameters.AddWithValue("$now",now); cmd.ExecuteNonQuery(); return new SupplierRecord(id,name,email,phone,address,notes,now,now,null);
    }
    public SupplierRecord? Update(string id,string name,string? email=null,string? phone=null,string? address=null,string? notes=null)
    { if(string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Le nom du fournisseur est obligatoire.",nameof(name)); var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="UPDATE supplier SET name=$n,email=$e,phone=$p,address=$a,notes=$nt,updated_at=$now WHERE id=$id AND deleted_at IS NULL;"; cmd.Parameters.AddWithValue("$id",id); cmd.Parameters.AddWithValue("$n",name.Trim()); cmd.Parameters.AddWithValue("$e",(object?)email??DBNull.Value); cmd.Parameters.AddWithValue("$p",(object?)phone??DBNull.Value); cmd.Parameters.AddWithValue("$a",(object?)address??DBNull.Value); cmd.Parameters.AddWithValue("$nt",(object?)notes??DBNull.Value); cmd.Parameters.AddWithValue("$now",now); if(cmd.ExecuteNonQuery()==0)return null; return List().FirstOrDefault(x=>x.Id==id); }
    public IReadOnlyList<SupplierRecord> List(bool includeDeleted=false)
    { using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="SELECT id,name,email,phone,address,notes,created_at,updated_at,deleted_at FROM supplier "+(includeDeleted?"":"WHERE deleted_at IS NULL ")+"ORDER BY name;"; var list=new List<SupplierRecord>(); using var r=cmd.ExecuteReader(); while(r.Read()) list.Add(new SupplierRecord(r.GetString(0),r.GetString(1),r.IsDBNull(2)?null:r.GetString(2),r.IsDBNull(3)?null:r.GetString(3),r.IsDBNull(4)?null:r.GetString(4),r.IsDBNull(5)?null:r.GetString(5),r.GetInt64(6),r.GetInt64(7),r.IsDBNull(8)?null:r.GetInt64(8))); return list; }
    public bool SoftDelete(string id) { using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="UPDATE supplier SET deleted_at=$now,updated_at=$now WHERE id=$id AND deleted_at IS NULL;"; cmd.Parameters.AddWithValue("$now",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); cmd.Parameters.AddWithValue("$id",id); return cmd.ExecuteNonQuery()>0; }
}


public sealed record ContractRecord(string Id,string? ContractNumber,string? ClientId,string? ProjectId,string? SiteId,string Title,string Status,double? Amount,string? Currency,long? StartDateUtc,long? EndDateUtc,string? Notes,long CreatedAtUtc,long UpdatedAtUtc,long? DeletedAtUtc);

public sealed class ContractService(DatabaseFactory factory)
{
    private static readonly HashSet<string> Statuses = new(StringComparer.Ordinal) { "draft", "active", "completed", "suspended", "cancelled", "expired" };
    private const string Columns = "id,contract_number,client_id,project_id,site_id,title,status,amount,currency,start_date,end_date,notes,created_at,updated_at,deleted_at";

    public ContractRecord Create(string title,string? clientId=null,string? projectId=null,string? siteId=null,string? contractNumber=null,string status="draft",double? amount=null,string? currency="DZD",long? startDateUtc=null,long? endDateUtc=null,string? notes=null)
    {
        Validate(title,status,amount,startDateUtc,endDateUtc,contractNumber);
        var id=Guid.NewGuid().ToString("N");var now=Now();
        using var c=factory.Open();using var tx=c.BeginTransaction();
        var number=string.IsNullOrWhiteSpace(contractNumber)?NextNumber(c,tx,now):contractNumber.Trim();
        using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText="INSERT INTO contract(id,contract_number,client_id,project_id,site_id,title,status,amount,currency,start_date,end_date,notes,created_at,updated_at) VALUES($id,$no,$cl,$pr,$si,$ti,$st,$am,$cu,$sd,$ed,$nt,$now,$now);";
        Bind(q,id,number,clientId,projectId,siteId,title,status,amount,currency,startDateUtc,endDateUtc,notes,now);
        q.ExecuteNonQuery();tx.Commit();return Get(id)!;
    }

    public ContractRecord? Update(string id,string title,string? clientId=null,string? projectId=null,string? siteId=null,string? contractNumber=null,string status="draft",double? amount=null,string? currency="DZD",long? startDateUtc=null,long? endDateUtc=null,string? notes=null)
    {
        Validate(title,status,amount,startDateUtc,endDateUtc,contractNumber);
        using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText="UPDATE contract SET contract_number=$no,client_id=$cl,project_id=$pr,site_id=$si,title=$ti,status=$st,amount=$am,currency=$cu,start_date=$sd,end_date=$ed,notes=$nt,updated_at=$now WHERE id=$id AND deleted_at IS NULL;";
        Bind(q,id,contractNumber,clientId,projectId,siteId,title,status,amount,currency,startDateUtc,endDateUtc,notes,Now());
        return q.ExecuteNonQuery()==0?null:Get(id);
    }

    public ContractRecord? Get(string id)
    {
        using var c=factory.Open();using var q=c.CreateCommand();q.CommandText=$"SELECT {Columns} FROM contract WHERE id=$id;";
        q.Parameters.AddWithValue("$id",id);using var r=q.ExecuteReader();return r.Read()?Read(r):null;
    }

    public IReadOnlyList<ContractRecord> List(string? search=null,string? status=null,bool includeDeleted=false,string sortBy="created",bool descending=true)
    {
        var order=sortBy switch{"number"=>"contract_number","title"=>"title","amount"=>"amount","start"=>"start_date","end"=>"end_date",_=>"created_at"};
        using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText=$"SELECT {Columns} FROM contract WHERE ($all=1 OR deleted_at IS NULL) AND ($s='' OR status=$s) AND ($q='' OR lower(coalesce(contract_number,'')||' '||title||' '||coalesce(notes,'')||' '||coalesce(currency,'')) LIKE '%'||lower($q)||'%') ORDER BY {order} {(descending?"DESC":"ASC")},id;";
        q.Parameters.AddWithValue("$all",includeDeleted?1:0);q.Parameters.AddWithValue("$s",status?.Trim()??"");q.Parameters.AddWithValue("$q",search?.Trim()??"");
        using var r=q.ExecuteReader();var rows=new List<ContractRecord>();while(r.Read())rows.Add(Read(r));return rows;
    }

    public bool Archive(string id){using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="UPDATE contract SET deleted_at=$t,updated_at=$t WHERE id=$id AND deleted_at IS NULL;";q.Parameters.AddWithValue("$t",Now());q.Parameters.AddWithValue("$id",id);return q.ExecuteNonQuery()>0;}

    private static string NextNumber(Microsoft.Data.Sqlite.SqliteConnection c,Microsoft.Data.Sqlite.SqliteTransaction tx,long now)
    {
        var year=DateTimeOffset.FromUnixTimeMilliseconds(now).UtcDateTime.Year;
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="SELECT COALESCE(MAX(CAST(substr(contract_number,10) AS INTEGER)),0)+1 FROM contract WHERE contract_number LIKE $prefix;";
        var prefix=$"CTR-{year}-";q.Parameters.AddWithValue("$prefix",prefix+"%");var next=Convert.ToInt32(q.ExecuteScalar());
        return prefix+next.ToString("D6",System.Globalization.CultureInfo.InvariantCulture);
    }
    private static void Validate(string title,string status,double? amount,long? start,long? end,string? number)
    {
        if(string.IsNullOrWhiteSpace(title)||title.Trim().Length>200)throw new ArgumentException("Le titre du contrat est obligatoire (200 caract\u00E8res maximum).",nameof(title));
        if(!Statuses.Contains(status))throw new ArgumentException("Statut de contrat invalide.",nameof(status));
        if(amount is <0||amount.HasValue&&!double.IsFinite(amount.Value))throw new ArgumentOutOfRangeException(nameof(amount),"Le montant doit \u00EAtre positif et fini.");
        if(start.HasValue&&end.HasValue&&end.Value<start.Value)throw new ArgumentException("La date de fin doit \u00EAtre post\u00E9rieure \u00E0 la date de d\u00E9but.");
        if(number?.Trim().Length>64)throw new ArgumentException("Le num\u00E9ro de contrat est limit\u00E9 \u00E0 64 caract\u00E8res.",nameof(number));
    }
    private static void Bind(Microsoft.Data.Sqlite.SqliteCommand q,string id,string? number,string? client,string? project,string? site,string title,string status,double? amount,string? currency,long? start,long? end,string? notes,long now)
    {q.Parameters.AddWithValue("$id",id);q.Parameters.AddWithValue("$no",(object?)BlankNull(number)??DBNull.Value);q.Parameters.AddWithValue("$cl",(object?)BlankNull(client)??DBNull.Value);q.Parameters.AddWithValue("$pr",(object?)BlankNull(project)??DBNull.Value);q.Parameters.AddWithValue("$si",(object?)BlankNull(site)??DBNull.Value);q.Parameters.AddWithValue("$ti",title.Trim());q.Parameters.AddWithValue("$st",status);q.Parameters.AddWithValue("$am",(object?)amount??DBNull.Value);q.Parameters.AddWithValue("$cu",(object?)BlankNull(currency)??DBNull.Value);q.Parameters.AddWithValue("$sd",(object?)start??DBNull.Value);q.Parameters.AddWithValue("$ed",(object?)end??DBNull.Value);q.Parameters.AddWithValue("$nt",(object?)BlankNull(notes)??DBNull.Value);q.Parameters.AddWithValue("$now",now);}
    private static string? BlankNull(string? value)=>string.IsNullOrWhiteSpace(value)?null:value.Trim();
    private static long Now()=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static ContractRecord Read(Microsoft.Data.Sqlite.SqliteDataReader r)=>new(r.GetString(0),N(r,1),N(r,2),N(r,3),N(r,4),r.GetString(5),r.GetString(6),r.IsDBNull(7)?null:r.GetDouble(7),N(r,8),r.IsDBNull(9)?null:r.GetInt64(9),r.IsDBNull(10)?null:r.GetInt64(10),N(r,11),r.GetInt64(12),r.GetInt64(13),r.IsDBNull(14)?null:r.GetInt64(14));
    private static string? N(Microsoft.Data.Sqlite.SqliteDataReader r,int i)=>r.IsDBNull(i)?null:r.GetString(i);
}

public sealed class InvoiceService(DatabaseFactory factory)
{
    public InvoiceRecord Create(string? number=null,string? clientId=null,string? supplierId=null,string status="draft",double amount=0,string? currency=null,long? issuedAtUtc=null,long? dueAtUtc=null,string? notes=null)
    {
        var id=Guid.NewGuid().ToString("N"); var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using var c=factory.Open(); using var cmd=c.CreateCommand();
        cmd.CommandText="INSERT INTO invoice(id,number,client_id,supplier_id,status,amount,currency,issued_at,due_at,notes,created_at,updated_at) VALUES($id,$n,$cl,$su,$st,$am,$cu,$is,$du,$nt,$now,$now);";
        cmd.Parameters.AddWithValue("$id",id); cmd.Parameters.AddWithValue("$n",(object?)number??DBNull.Value); cmd.Parameters.AddWithValue("$cl",(object?)clientId??DBNull.Value);
        cmd.Parameters.AddWithValue("$su",(object?)supplierId??DBNull.Value); cmd.Parameters.AddWithValue("$st",status); cmd.Parameters.AddWithValue("$am",amount);
        cmd.Parameters.AddWithValue("$cu",(object?)currency??DBNull.Value); cmd.Parameters.AddWithValue("$is",(object?)issuedAtUtc??DBNull.Value);
        cmd.Parameters.AddWithValue("$du",(object?)dueAtUtc??DBNull.Value); cmd.Parameters.AddWithValue("$nt",(object?)notes??DBNull.Value); cmd.Parameters.AddWithValue("$now",now);
        cmd.ExecuteNonQuery();
        return new InvoiceRecord(id,number,clientId,supplierId,status,amount,currency,issuedAtUtc,dueAtUtc,null,notes,now,now,null);
    }
    public IReadOnlyList<InvoiceRecord> List(bool includeDeleted=false)
    {
        using var c=factory.Open(); using var cmd=c.CreateCommand();
        cmd.CommandText="SELECT id,number,client_id,supplier_id,status,amount,currency,issued_at,due_at,paid_at,notes,created_at,updated_at,deleted_at FROM invoice "+(includeDeleted?"":"WHERE deleted_at IS NULL ")+"ORDER BY created_at DESC;";
        var list=new List<InvoiceRecord>(); using var r=cmd.ExecuteReader();
        while(r.Read()) list.Add(new InvoiceRecord(r.GetString(0),r.IsDBNull(1)?null:r.GetString(1),r.IsDBNull(2)?null:r.GetString(2),r.IsDBNull(3)?null:r.GetString(3),r.GetString(4),r.GetDouble(5),r.IsDBNull(6)?null:r.GetString(6),r.IsDBNull(7)?null:r.GetInt64(7),r.IsDBNull(8)?null:r.GetInt64(8),r.IsDBNull(9)?null:r.GetInt64(9),r.IsDBNull(10)?null:r.GetString(10),r.GetInt64(11),r.GetInt64(12),r.IsDBNull(13)?null:r.GetInt64(13)));
        return list;
    }
    public bool MarkPaid(string id) { using var c=factory.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="UPDATE invoice SET status='paid', paid_at=$now, updated_at=$now WHERE id=$id;"; cmd.Parameters.AddWithValue("$now",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); cmd.Parameters.AddWithValue("$id",id); return cmd.ExecuteNonQuery()>0; }
}

public sealed class VehicleService(DatabaseFactory factory)
{
    public VehicleRecord Create(string plate, string? clientId=null,string? make=null,string? model=null,int? year=null,long? insuranceExpiryUtc=null,long? inspectionExpiryUtc=null,string? notes=null)
    {
        var id=Guid.NewGuid().ToString("N"); var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using var c=factory.Open(); using var cmd=c.CreateCommand();
        cmd.CommandText="INSERT INTO vehicle(id,client_id,plate,make,model,year,insurance_expiry,inspection_expiry,notes,created_at,updated_at) VALUES($id,$cl,$pl,$mk,$mo,$yr,$ie,$ipe,$nt,$now,$now);";
        cmd.Parameters.AddWithValue("$id",id); cmd.Parameters.AddWithValue("$cl",(object?)clientId??DBNull.Value); cmd.Parameters.AddWithValue("$pl",plate);
        cmd.Parameters.AddWithValue("$mk",(object?)make??DBNull.Value); cmd.Parameters.AddWithValue("$mo",(object?)model??DBNull.Value);
        cmd.Parameters.AddWithValue("$yr",(object?)year??DBNull.Value); cmd.Parameters.AddWithValue("$ie",(object?)insuranceExpiryUtc??DBNull.Value);
        cmd.Parameters.AddWithValue("$ipe",(object?)inspectionExpiryUtc??DBNull.Value); cmd.Parameters.AddWithValue("$nt",(object?)notes??DBNull.Value); cmd.Parameters.AddWithValue("$now",now);
        cmd.ExecuteNonQuery();
        return new VehicleRecord(id,clientId,plate,make,model,year,insuranceExpiryUtc,inspectionExpiryUtc,notes,now,now,null);
    }
    public IReadOnlyList<VehicleRecord> List(bool includeDeleted=false)
    {
        using var c=factory.Open(); using var cmd=c.CreateCommand();
        cmd.CommandText="SELECT id,client_id,plate,make,model,year,insurance_expiry,inspection_expiry,notes,created_at,updated_at,deleted_at FROM vehicle "+(includeDeleted?"":"WHERE deleted_at IS NULL ")+"ORDER BY plate;";
        var list=new List<VehicleRecord>(); using var r=cmd.ExecuteReader();
        while(r.Read()) list.Add(new VehicleRecord(r.GetString(0),r.IsDBNull(1)?null:r.GetString(1),r.GetString(2),r.IsDBNull(3)?null:r.GetString(3),r.IsDBNull(4)?null:r.GetString(4),r.IsDBNull(5)?null:r.GetInt32(5),r.IsDBNull(6)?null:r.GetInt64(6),r.IsDBNull(7)?null:r.GetInt64(7),r.IsDBNull(8)?null:r.GetString(8),r.GetInt64(9),r.GetInt64(10),r.IsDBNull(11)?null:r.GetInt64(11)));
        return list;
    }
}