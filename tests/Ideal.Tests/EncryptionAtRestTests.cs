using System.Security.Cryptography;
using System.Text;
using Ideal.Data;
using Xunit;

namespace Ideal.Tests;

public sealed class EncryptionAtRestTests
{
    [Fact]
    public void Database_file_is_encrypted_not_plain_sqlite()
    {
        using var db = new TempDatabase();
        db.Documents.Create("doc-1", "Contrat de confidentialité", "Clients", "Contrat", "device-a");

        // Force everything to disk and drop pooled handles.
        using (var c = db.Factory.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            cmd.ExecuteNonQuery();
        }

        var bytes = File.ReadAllBytes(db.DatabasePath);
        var header = Encoding.ASCII.GetString(bytes, 0, Math.Min(16, bytes.Length));

        Assert.DoesNotContain("SQLite format 3", header);
        // A plaintext title must not appear anywhere in the file.
        var asText = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain("Contrat de confidentialité", asText);
    }

    [Fact]
    public void Wrong_key_cannot_open_database()
    {
        using var db = new TempDatabase();
        db.Documents.Create("doc-1", "Document", null, null, "device-a");

        var wrong = new DatabaseFactory(db.DatabasePath, RandomNumberGenerator.GetBytes(32));
        Assert.False(wrong.CanOpenWithKey());
        Assert.True(db.Factory.CanOpenWithKey());
    }

    [Fact]
    public void Migrations_are_idempotent()
    {
        using var db = new TempDatabase();

        using var connection = db.Factory.Open();
        var applied = Migrations.Migrate(connection);

        Assert.Empty(applied);
        Assert.Equal(Migrations.CurrentVersion, Migrations.GetVersion(connection));
    }
}
