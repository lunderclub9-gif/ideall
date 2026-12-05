using Ideal.Contracts;
using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record FolderRecord(string Id, string? ParentId, string Name, int Depth, long CreatedAtUtc, long UpdatedAtUtc, long? DeletedAtUtc);

public sealed class FolderService(DatabaseFactory factory)
{
    public const int MaxDepth = 32;

    public FolderRecord Create(string name, string? parentId = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Nom de dossier vide.", nameof(name));

        int depth = 0;
        if (parentId is not null)
        {
            var parent = Get(parentId) ?? throw new InvalidOperationException("Dossier parent introuvable.");
            if (parent.DeletedAtUtc is not null) throw new InvalidOperationException(Strings.Dossier_parent_supprim_1);
            depth = parent.Depth + 1;
            if (depth > MaxDepth) throw new InvalidOperationException($"Profondeur maximale de {MaxDepth} depassee.");
        }

        var id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO folder(id, parent_id, name, depth, created_at, updated_at) VALUES ($id,$p,$n,$d,$now,$now);";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$p", (object?)parentId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$n", name.Trim());
        cmd.Parameters.AddWithValue("$d", depth);
        cmd.Parameters.AddWithValue("$now", now);
        cmd.ExecuteNonQuery();
        return new FolderRecord(id, parentId, name.Trim(), depth, now, now, null);
    }

    public FolderRecord? Get(string id)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, parent_id, name, depth, created_at, updated_at, deleted_at FROM folder WHERE id=$id;";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? Read(r) : null;
    }

    public IReadOnlyList<FolderRecord> List(string? parentId = null, bool includeDeleted = false)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        var where = parentId is null ? "parent_id IS NULL" : "parent_id = $p";
        if (!includeDeleted) where += " AND deleted_at IS NULL";
        cmd.CommandText = $"SELECT id, parent_id, name, depth, created_at, updated_at, deleted_at FROM folder WHERE {where} ORDER BY name;";
        if (parentId is not null) cmd.Parameters.AddWithValue("$p", parentId);
        var list = new List<FolderRecord>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(Read(r));
        return list;
    }

    public bool Rename(string id, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE folder SET name=$n, updated_at=$now WHERE id=$id AND deleted_at IS NULL;";
        cmd.Parameters.AddWithValue("$n", name.Trim());
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    public bool Move(string id, string? newParentId)
    {
        var folder = Get(id);
        if (folder is null || folder.DeletedAtUtc is not null) return false;
        int newDepth = 0;
        if (newParentId is not null)
        {
            var parent = Get(newParentId);
            if (parent is null || parent.DeletedAtUtc is not null) return false;
            newDepth = parent.Depth + 1;
            if (newDepth > MaxDepth) return false;
            // prevent moving into own descendant
            if (IsDescendant(newParentId, id)) return false;
        }

        using var c = factory.Open();
        using var tx = c.BeginTransaction();
        // update this folder
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE folder SET parent_id=$p, depth=$d, updated_at=$now WHERE id=$id;";
            cmd.Parameters.AddWithValue("$p", (object?)newParentId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$d", newDepth);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        // recompute depths of descendants
        RecomputeDepths(c, tx, id, newDepth);
        tx.Commit();
        return true;
    }

    public bool SoftDelete(string id)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE folder SET deleted_at=$now, updated_at=$now WHERE id=$id AND deleted_at IS NULL;";
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    public bool Restore(string id)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE folder SET deleted_at=NULL, updated_at=$now WHERE id=$id;";
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    private bool IsDescendant(string candidate, string ancestor)
    {
        var cur = Get(candidate);
        while (cur is not null)
        {
            if (cur.Id == ancestor) return true;
            if (cur.ParentId is null) return false;
            cur = Get(cur.ParentId);
        }
        return false;
    }

    private static void RecomputeDepths(SqliteConnection c, SqliteTransaction tx, string rootId, int rootDepth)
    {
        // BFS
        var queue = new Queue<(string id, int depth)>();
        queue.Enqueue((rootId, rootDepth));
        while (queue.Count > 0)
        {
            var (id, depth) = queue.Dequeue();
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT id FROM folder WHERE parent_id=$p AND deleted_at IS NULL;";
            cmd.Parameters.AddWithValue("$p", id);
            var children = new List<string>();
            using (var r = cmd.ExecuteReader()) while (r.Read()) children.Add(r.GetString(0));
            foreach (var child in children)
            {
                using var up = c.CreateCommand();
                up.Transaction = tx;
                up.CommandText = "UPDATE folder SET depth=$d, updated_at=$now WHERE id=$id;";
                up.Parameters.AddWithValue("$d", depth + 1);
                up.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                up.Parameters.AddWithValue("$id", child);
                up.ExecuteNonQuery();
                queue.Enqueue((child, depth + 1));
            }
        }
    }

    private static FolderRecord Read(SqliteDataReader r) => new(
        r.GetString(0),
        r.IsDBNull(1) ? null : r.GetString(1),
        r.GetString(2),
        r.GetInt32(3),
        r.GetInt64(4),
        r.GetInt64(5),
        r.IsDBNull(6) ? null : r.GetInt64(6));
}