using Ideal.Contracts;
using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record CategoryRecord(string Id, string Name, string? Color);

public sealed class CategoryService(DatabaseFactory factory)
{
    public CategoryRecord Create(string name, string? color = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException(Strings.Nom_de_cat_gorie_vide_0, nameof(name));
        var id = Guid.NewGuid().ToString("N");
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO category(id, name, color) VALUES ($id,$n,$c);";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$n", name.Trim());
        cmd.Parameters.AddWithValue("$c", (object?)color ?? DBNull.Value);
        cmd.ExecuteNonQuery();
        return new CategoryRecord(id, name.Trim(), color);
    }

    public IReadOnlyList<CategoryRecord> List()
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, name, color FROM category ORDER BY name;";
        var list = new List<CategoryRecord>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new CategoryRecord(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)));
        return list;
    }

    public bool Delete(string id)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM category WHERE id=$id;";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery() > 0;
    }
}