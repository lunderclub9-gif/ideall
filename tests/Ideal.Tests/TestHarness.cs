using System.Security.Cryptography;
using Ideal.Data;

namespace Ideal.Tests;

public sealed class TempDatabase : IDisposable
{
    public string Directory { get; }
    public string DatabasePath { get; }
    public byte[] Key { get; }
    public DatabaseFactory Factory { get; }
    public DocumentService Documents { get; }

    public TempDatabase(byte[]? key = null)
    {
        Directory = Path.Combine(Path.GetTempPath(), "ideal-tests-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Directory);
        DatabasePath = Path.Combine(Directory, "ideal.db");
        Key = key ?? RandomNumberGenerator.GetBytes(32);
        Factory = new DatabaseFactory(DatabasePath, Key);
        Migrations.Migrate(Factory);
        Documents = new DocumentService(Factory);
    }

    public void Dispose()
    {
        try { System.IO.Directory.Delete(Directory, recursive: true); } catch (IOException) { }
    }
}
