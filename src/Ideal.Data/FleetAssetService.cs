using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record FleetAssetRecord(string Id,string AssetType,string Name,string? Registration,string? Make,string? Model,string? SerialNumber,string OwnershipType,string? OwnerName,string? AssignedEmployeeId,string? ProjectId,string Status,long? MaintenanceDueUtc,long? InsuranceExpiryUtc,long? InspectionExpiryUtc,long? PurchaseDateUtc,decimal? PurchaseValue,string? Notes,long CreatedAtUtc,long UpdatedAtUtc,long? DeletedAtUtc);
public sealed record AssetExpenseRecord(string Id,string AssetId,decimal Amount,long ExpenseDateUtc,string Category,string? Supplier,string? Notes,long CreatedAtUtc);

public sealed class FleetAssetService(DatabaseFactory factory)
{
    private const string Columns="id,asset_type,name,registration,make,model,serial_number,ownership_type,owner_name,assigned_employee_id,project_id,status,maintenance_due,insurance_expiry,inspection_expiry,purchase_date,purchase_value,notes,created_at,updated_at,deleted_at";
    private static long Now()=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static string? Blank(string? x)=>string.IsNullOrWhiteSpace(x)?null:x.Trim();
    private static string Money(decimal x)=>decimal.Round(x,2,MidpointRounding.AwayFromZero).ToString("0.00",CultureInfo.InvariantCulture);
    private static string? N(SqliteDataReader r,int i)=>r.IsDBNull(i)?null:r.GetString(i);

    public FleetAssetRecord Create(string assetType,string name,string? registration=null,string? make=null,string? model=null,string? serialNumber=null,string ownershipType="company",string? ownerName=null,string? assignedEmployeeId=null,string? projectId=null,string status="available",long? maintenanceDueUtc=null,long? insuranceExpiryUtc=null,long? inspectionExpiryUtc=null,long? purchaseDateUtc=null,decimal? purchaseValue=null,string? notes=null)
    {
        Validate(assetType,name,registration,ownershipType,status,purchaseValue);
        var id=Guid.NewGuid().ToString("N");var now=Now();using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText="INSERT INTO fleet_asset(id,asset_type,name,registration,make,model,serial_number,ownership_type,owner_name,assigned_employee_id,project_id,status,maintenance_due,insurance_expiry,inspection_expiry,purchase_date,purchase_value,notes,created_at,updated_at) VALUES($id,$type,$name,$reg,$make,$model,$serial,$ownership,$owner,$employee,$project,$status,$maintenance,$insurance,$inspection,$purchaseDate,$purchaseValue,$notes,$now,$now);";
        Bind(q,id,assetType,name,registration,make,model,serialNumber,ownershipType,ownerName,assignedEmployeeId,projectId,status,maintenanceDueUtc,insuranceExpiryUtc,inspectionExpiryUtc,purchaseDateUtc,purchaseValue,notes,now);
        q.ExecuteNonQuery();return Get(id)!;
    }

    public FleetAssetRecord? Update(string id,string assetType,string name,string? registration=null,string? make=null,string? model=null,string? serialNumber=null,string ownershipType="company",string? ownerName=null,string? assignedEmployeeId=null,string? projectId=null,string status="available",long? maintenanceDueUtc=null,long? insuranceExpiryUtc=null,long? inspectionExpiryUtc=null,long? purchaseDateUtc=null,decimal? purchaseValue=null,string? notes=null)
    {
        Validate(assetType,name,registration,ownershipType,status,purchaseValue);using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText="UPDATE fleet_asset SET asset_type=$type,name=$name,registration=$reg,make=$make,model=$model,serial_number=$serial,ownership_type=$ownership,owner_name=$owner,assigned_employee_id=$employee,project_id=$project,status=$status,maintenance_due=$maintenance,insurance_expiry=$insurance,inspection_expiry=$inspection,purchase_date=$purchaseDate,purchase_value=$purchaseValue,notes=$notes,updated_at=$now WHERE id=$id AND deleted_at IS NULL;";
        Bind(q,id,assetType,name,registration,make,model,serialNumber,ownershipType,ownerName,assignedEmployeeId,projectId,status,maintenanceDueUtc,insuranceExpiryUtc,inspectionExpiryUtc,purchaseDateUtc,purchaseValue,notes,Now());
        return q.ExecuteNonQuery()==0?null:Get(id);
    }

    public FleetAssetRecord? Get(string id)
    {
        using var c=factory.Open();using var q=c.CreateCommand();q.CommandText=$"SELECT {Columns} FROM fleet_asset WHERE id=$id;";q.Parameters.AddWithValue("$id",id);
        using var r=q.ExecuteReader();return r.Read()?Read(r):null;
    }

    public IReadOnlyList<FleetAssetRecord> List(string? assetType=null,string? search=null,string? status=null,bool includeDeleted=false)
    {
        if(!string.IsNullOrEmpty(assetType)&&assetType is not("vehicle" or "equipment"))throw new ArgumentException("Type d'actif invalide.",nameof(assetType));
        using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText=$"SELECT {Columns} FROM fleet_asset WHERE ($all=1 OR deleted_at IS NULL) AND ($type='' OR asset_type=$type) AND ($status='' OR status=$status) AND ($s='' OR lower(name||' '||coalesce(registration,'')||' '||coalesce(make,'')||' '||coalesce(model,'')||' '||coalesce(serial_number,'')) LIKE '%'||lower($s)||'%') ORDER BY name,id;";
        q.Parameters.AddWithValue("$all",includeDeleted?1:0);q.Parameters.AddWithValue("$type",assetType??"");q.Parameters.AddWithValue("$status",status??"");q.Parameters.AddWithValue("$s",search?.Trim()??"");
        using var r=q.ExecuteReader();var rows=new List<FleetAssetRecord>();while(r.Read())rows.Add(Read(r));return rows;
    }

    public bool Archive(string id){using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="UPDATE fleet_asset SET deleted_at=$t,updated_at=$t,status='retired' WHERE id=$id AND deleted_at IS NULL;";q.Parameters.AddWithValue("$t",Now());q.Parameters.AddWithValue("$id",id);return q.ExecuteNonQuery()==1;}

    public AssetExpenseRecord AddExpense(string assetId,decimal amount,long expenseDateUtc,string category,string? supplier=null,string? notes=null)
    {
        if(amount<=0||amount>999999999999m)throw new ArgumentOutOfRangeException(nameof(amount),"La dépense doit être positive.");
        if(string.IsNullOrWhiteSpace(category)||category.Trim().Length>100)throw new ArgumentException("Catégorie obligatoire (100 caractères maximum).",nameof(category));
        using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="SELECT count(*) FROM fleet_asset WHERE id=$id AND deleted_at IS NULL;";q.Parameters.AddWithValue("$id",assetId);
        if(Convert.ToInt32(q.ExecuteScalar())!=1)throw new KeyNotFoundException("Véhicule ou équipement introuvable.");
        var id=Guid.NewGuid().ToString("N");var now=Now();using var add=c.CreateCommand();
        add.CommandText="INSERT INTO asset_expense(id,asset_id,amount,expense_date,category,supplier,notes,created_at) VALUES($id,$asset,$amount,$date,$category,$supplier,$notes,$now);";
        add.Parameters.AddWithValue("$id",id);add.Parameters.AddWithValue("$asset",assetId);add.Parameters.AddWithValue("$amount",Money(amount));add.Parameters.AddWithValue("$date",expenseDateUtc);
        add.Parameters.AddWithValue("$category",category.Trim());add.Parameters.AddWithValue("$supplier",(object?)Blank(supplier)??DBNull.Value);add.Parameters.AddWithValue("$notes",(object?)Blank(notes)??DBNull.Value);add.Parameters.AddWithValue("$now",now);add.ExecuteNonQuery();
        return new AssetExpenseRecord(id,assetId,amount,expenseDateUtc,category.Trim(),Blank(supplier),Blank(notes),now);
    }

    public IReadOnlyList<AssetExpenseRecord> Expenses(string assetId)
    {
        using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="SELECT id,asset_id,amount,expense_date,category,supplier,notes,created_at FROM asset_expense WHERE asset_id=$id ORDER BY expense_date DESC,id;";
        q.Parameters.AddWithValue("$id",assetId);using var r=q.ExecuteReader();var rows=new List<AssetExpenseRecord>();
        while(r.Read())rows.Add(new AssetExpenseRecord(r.GetString(0),r.GetString(1),decimal.Parse(r.GetString(2),CultureInfo.InvariantCulture),r.GetInt64(3),r.GetString(4),N(r,5),N(r,6),r.GetInt64(7)));return rows;
    }

    private static void Validate(string type,string name,string? registration,string ownership,string status,decimal? purchaseValue)
    {
        if(type is not("vehicle" or "equipment"))throw new ArgumentException("Type d'actif invalide.",nameof(type));
        if(string.IsNullOrWhiteSpace(name)||name.Trim().Length>200)throw new ArgumentException("Nom obligatoire (200 caractères maximum).",nameof(name));
        if(type=="vehicle"&&string.IsNullOrWhiteSpace(registration))throw new ArgumentException("L'immatriculation est obligatoire pour un véhicule.",nameof(registration));
        if(registration?.Trim().Length>40)throw new ArgumentException("Immatriculation trop longue.",nameof(registration));
        if(ownership is not("company" or "leased" or "personal"))throw new ArgumentException("Type de propriété invalide.",nameof(ownership));
        if(status is not("available" or "in_use" or "maintenance" or "retired"))throw new ArgumentException("Statut d'actif invalide.",nameof(status));
        if(purchaseValue is <0||purchaseValue.HasValue&&!decimal.IsFinite(purchaseValue.Value))throw new ArgumentOutOfRangeException(nameof(purchaseValue));
    }
    private static void Bind(SqliteCommand q,string id,string type,string name,string? registration,string? make,string? model,string? serial,string ownership,string? owner,string? employee,string? project,string status,long? maintenance,long? insurance,long? inspection,long? purchaseDate,decimal? purchaseValue,string? notes,long now)
    {
        q.Parameters.AddWithValue("$id",id);q.Parameters.AddWithValue("$type",type);q.Parameters.AddWithValue("$name",name.Trim());q.Parameters.AddWithValue("$reg",(object?)Blank(registration)??DBNull.Value);
        q.Parameters.AddWithValue("$make",(object?)Blank(make)??DBNull.Value);q.Parameters.AddWithValue("$model",(object?)Blank(model)??DBNull.Value);q.Parameters.AddWithValue("$serial",(object?)Blank(serial)??DBNull.Value);
        q.Parameters.AddWithValue("$ownership",ownership);q.Parameters.AddWithValue("$owner",(object?)Blank(owner)??DBNull.Value);q.Parameters.AddWithValue("$employee",(object?)Blank(employee)??DBNull.Value);
        q.Parameters.AddWithValue("$project",(object?)Blank(project)??DBNull.Value);q.Parameters.AddWithValue("$status",status);q.Parameters.AddWithValue("$maintenance",(object?)maintenance??DBNull.Value);
        q.Parameters.AddWithValue("$insurance",(object?)insurance??DBNull.Value);q.Parameters.AddWithValue("$inspection",(object?)inspection??DBNull.Value);q.Parameters.AddWithValue("$purchaseDate",(object?)purchaseDate??DBNull.Value);
        q.Parameters.AddWithValue("$purchaseValue",(object?)(purchaseValue.HasValue?Money(purchaseValue.Value):null)??DBNull.Value);q.Parameters.AddWithValue("$notes",(object?)Blank(notes)??DBNull.Value);q.Parameters.AddWithValue("$now",now);
    }
    private static FleetAssetRecord Read(SqliteDataReader r)=>new(r.GetString(0),r.GetString(1),r.GetString(2),N(r,3),N(r,4),N(r,5),N(r,6),r.GetString(7),N(r,8),N(r,9),N(r,10),r.GetString(11),r.IsDBNull(12)?null:r.GetInt64(12),r.IsDBNull(13)?null:r.GetInt64(13),r.IsDBNull(14)?null:r.GetInt64(14),r.IsDBNull(15)?null:r.GetInt64(15),r.IsDBNull(16)?null:decimal.Parse(r.GetString(16),CultureInfo.InvariantCulture),N(r,17),r.GetInt64(18),r.GetInt64(19),r.IsDBNull(20)?null:r.GetInt64(20));
}
