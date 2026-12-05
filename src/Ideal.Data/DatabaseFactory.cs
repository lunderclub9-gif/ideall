using Microsoft.Data.Sqlite;

namespace Ideal.Data;

/// <summary>
/// Opens SQLCipher databases. The key is passed as a raw 32-byte hex literal
/// (never a passphrase), so SQLCipher skips its KDF and there is no password
/// anywhere in a connection string, a log line or a command line.
/// </summary>
public sealed class DatabaseFactory
{
    static DatabaseFactory()
    {
        // Bind SQLitePCLRaw to the SQLCipher provider (bundle_e_sqlcipher).
        SQLitePCL.Batteries_V2.Init();
    }

    public string DatabasePath { get; }
    private readonly string _keyHex;

    public DatabaseFactory(string databasePath, ReadOnlySpan<byte> key)
    {
        if (key.Length != 32) throw new ArgumentException("The database key must be 32 bytes.", nameof(key));
        DatabasePath = databasePath;
        _keyHex = Convert.ToHexString(key);
    }

    public SqliteConnection Open()
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false
        };

        var connection = new SqliteConnection(csb.ToString());
        connection.Open();

        using var cmd = connection.CreateCommand();
        // The key MUST be the first statement executed on a fresh connection.
        cmd.CommandText =
            $"PRAGMA key = \"x'{_keyHex}'\";" +
            "PRAGMA cipher_memory_security = ON;" +
            "PRAGMA journal_mode = WAL;" +
            "PRAGMA synchronous = NORMAL;" +
            "PRAGMA foreign_keys = ON;" +
            "PRAGMA busy_timeout = 5000;";
        cmd.ExecuteNonQuery();

        return connection;
    }

    /// <summary>Returns true when the key actually decrypts the file.</summary>
    public bool CanOpenWithKey()
    {
        try
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM sqlite_master;";
            cmd.ExecuteScalar();
            return true;
        }
        catch (SqliteException)
        {
            return false;
        }
    }
}
