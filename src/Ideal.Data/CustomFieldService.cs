using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed class CustomFieldService(DatabaseFactory factory)
{
    public void Set(string documentId, string key, string? value)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO document_field(document_id, key, value) VALUES ($d,$k,$v) " +
                          "ON CONFLICT(document_id, key) DO UPDATE SET value=$v;";
        cmd.Parameters.AddWithValue("$d", documentId);
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", (object?)value ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyDictionary<string, string?> Get(string documentId)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT key, value FROM document_field WHERE document_id=$d;";
        cmd.Parameters.AddWithValue("$d", documentId);
        var dict = new Dictionary<string, string?>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) dict[r.GetString(0)] = r.IsDBNull(1) ? null : r.GetString(1);
        return dict;
    }

    public bool Delete(string documentId, string key)
    {
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM document_field WHERE document_id=$d AND key=$k;";
        cmd.Parameters.AddWithValue("$d", documentId);
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteNonQuery() > 0;
    }
}