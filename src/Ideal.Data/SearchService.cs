using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record SearchResult(string DocumentId, string Title, double Rank);

public sealed class SearchService(DatabaseFactory factory)
{
    public IReadOnlyList<SearchResult> Search(string query, int limit = 50)
    {
        if (string.IsNullOrWhiteSpace(query)) return Array.Empty<SearchResult>();
        using var c = factory.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT d.id, d.title, bm25(document_fts) AS rank " +
                          "FROM document_fts f JOIN document d ON d.rowid = f.rowid " +
                          "WHERE document_fts MATCH $q AND d.deleted_at IS NULL " +
                          "ORDER BY rank LIMIT $lim;";
        cmd.Parameters.AddWithValue("$q", query);
        cmd.Parameters.AddWithValue("$lim", limit);
        var list = new List<SearchResult>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new SearchResult(r.GetString(0), r.GetString(1), r.GetDouble(2)));
        return list;
    }
}