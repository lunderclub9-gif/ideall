using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record EntityAttachmentRecord(string Id,string EntityType,string EntityId,string Name,string BlobHash,long SizeBytes,string? Mime,long CreatedAtUtc,string? CreatedByDevice);
public sealed record EntityAttachmentDownload(EntityAttachmentRecord Attachment,byte[] Content);

/// <summary>Encrypted attachments owned by employee, project or construction-site records.</summary>
public sealed class EntityAttachmentService(DatabaseFactory factory,BlobStore blobs)
{
    private const int MaxBytes = 5 * 1024 * 1024;

    public EntityAttachmentRecord Add(string entityType,string entityId,string name,byte[] content,string? mime=null,string? device=null)
    {
        ValidateOwner(entityType,entityId);
        if(string.IsNullOrWhiteSpace(name)||name.Trim().Length>255)throw new ArgumentException("Attachment name is required and limited to 255 characters.");
        ArgumentNullException.ThrowIfNull(content);
        if(content.Length==0||content.Length>MaxBytes)throw new ArgumentOutOfRangeException(nameof(content),"Attachment size must be between 1 byte and 5 MB.");
        if(mime?.Length>127)throw new ArgumentException("MIME type is too long.");
        lock(BlobStore.LifecycleLock)
        {
            EnsureOwnerExists(entityType,entityId);
            var hash=blobs.Store(content);
            var id=Guid.NewGuid().ToString("N");
            var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            try
            {
                using var c=factory.Open();
                using var tx=c.BeginTransaction();
                using var q=c.CreateCommand();
                q.Transaction=tx;
                q.CommandText="INSERT INTO entity_attachment(id,entity_type,entity_id,blob_hash,name,mime,size_bytes,created_at,created_by_device) VALUES($id,$t,$e,$h,$n,$m,$s,$c,$d);";
                q.Parameters.AddWithValue("$id",id);q.Parameters.AddWithValue("$t",entityType);q.Parameters.AddWithValue("$e",entityId);
                q.Parameters.AddWithValue("$h",hash);q.Parameters.AddWithValue("$n",name.Trim());q.Parameters.AddWithValue("$m",(object?)mime??DBNull.Value);
                q.Parameters.AddWithValue("$s",content.Length);q.Parameters.AddWithValue("$c",now);q.Parameters.AddWithValue("$d",(object?)device??DBNull.Value);
                q.ExecuteNonQuery();tx.Commit();
            }
            catch{blobs.Delete(hash);throw;}
            return Get(id)!;
        }
    }

    public IReadOnlyList<EntityAttachmentRecord> List(string entityType,string entityId)
    {
        ValidateOwner(entityType,entityId);
        using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText="SELECT id,entity_type,entity_id,name,blob_hash,size_bytes,mime,created_at,created_by_device FROM entity_attachment WHERE entity_type=$t AND entity_id=$e ORDER BY created_at,name;";
        q.Parameters.AddWithValue("$t",entityType);q.Parameters.AddWithValue("$e",entityId);
        using var r=q.ExecuteReader();var rows=new List<EntityAttachmentRecord>();
        while(r.Read())rows.Add(Read(r));return rows;
    }

    public EntityAttachmentRecord? Get(string id)
    {
        using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText="SELECT id,entity_type,entity_id,name,blob_hash,size_bytes,mime,created_at,created_by_device FROM entity_attachment WHERE id=$id;";
        q.Parameters.AddWithValue("$id",id);using var r=q.ExecuteReader();return r.Read()?Read(r):null;
    }

    public EntityAttachmentDownload? Download(string id,string entityType,string entityId)
    {
        var record=Get(id);
        if(record is null||record.EntityType!=entityType||record.EntityId!=entityId)return null;
        var content=blobs.Read(record.BlobHash);
        if(content is null)throw new CryptographicException("Attachment authentication or hash verification failed.");
        return new EntityAttachmentDownload(record,content);
    }

    public bool Delete(string id,string entityType,string entityId)
    {
        lock(BlobStore.LifecycleLock)
        {
            string? hash=null;
            using(var c=factory.Open())
            using(var tx=c.BeginTransaction())
            {
                using var q=c.CreateCommand();q.Transaction=tx;
                q.CommandText="SELECT blob_hash FROM entity_attachment WHERE id=$id AND entity_type=$t AND entity_id=$e;";
                q.Parameters.AddWithValue("$id",id);q.Parameters.AddWithValue("$t",entityType);q.Parameters.AddWithValue("$e",entityId);
                hash=q.ExecuteScalar() as string;
                if(hash is null)return false;
                using var del=c.CreateCommand();del.Transaction=tx;del.CommandText="DELETE FROM entity_attachment WHERE id=$id;";
                del.Parameters.AddWithValue("$id",id);del.ExecuteNonQuery();tx.Commit();
            }
            blobs.Delete(hash);return true;
        }
    }

    private void EnsureOwnerExists(string type,string id)
    {
        var table=type switch{"employee"=>"employee","project"=>"project","site"=>"construction_site","contract"=>"contract","vehicle"=>"fleet_asset","equipment"=>"fleet_asset","reminder"=>"reminder_rule","task"=>"task",_=>throw new ArgumentOutOfRangeException(nameof(type))};
        using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText=type is "vehicle" or "equipment" ? "SELECT count(*) FROM fleet_asset WHERE id=$id AND asset_type=$type AND deleted_at IS NULL;" : $"SELECT count(*) FROM {table} WHERE id=$id AND deleted_at IS NULL;";
        if(type is "vehicle" or "equipment")q.Parameters.AddWithValue("$type",type);
        q.Parameters.AddWithValue("$id",id);
        if(Convert.ToInt64(q.ExecuteScalar())!=1)throw new KeyNotFoundException("Attachment owner was not found or is archived.");
    }

    private static void ValidateOwner(string type,string id)
    {
        if(type is not("employee" or "project" or "site" or "contract" or "vehicle" or "equipment" or "reminder" or "task"))throw new ArgumentException("Unsupported attachment owner type.",nameof(type));
        if(string.IsNullOrWhiteSpace(id))throw new ArgumentException("Attachment owner ID is required.",nameof(id));
    }

    private static EntityAttachmentRecord Read(SqliteDataReader r)=>new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetInt64(5),r.IsDBNull(6)?null:r.GetString(6),r.GetInt64(7),r.IsDBNull(8)?null:r.GetString(8));
}
