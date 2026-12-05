using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record DocTypeRecord(string Id, string Name, string SchemaJson);

public sealed class DocTypeService(DatabaseFactory factory)
{
    public DocTypeRecord Create(string name, string schemaJson = "{}")
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Nom de type vide.", nameof(name));
        var id = Guid.NewGuid().ToString("N");
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO document_type(id, name, schema) VALUES ($id,$n,$s);";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$n", name.Trim());
        cmd.Parameters.AddWithValue("$s", schemaJson);
        cmd.ExecuteNonQuery();
        return new DocTypeRecord(id, name.Trim(), schemaJson);
    }

    public IReadOnlyList<DocTypeRecord> List()
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, name, schema FROM document_type ORDER BY name;";
        var list = new List<DocTypeRecord>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new DocTypeRecord(r.GetString(0), r.GetString(1), r.GetString(2)));
        return list;
    }
}