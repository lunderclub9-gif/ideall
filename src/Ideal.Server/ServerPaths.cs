using System.Security.Cryptography;
using Ideal.Security;

namespace Ideal.Server;

/// <summary>
/// Filesystem layout of an IDEAL installation. Creating the layout never creates key
/// material: an unprovisioned install must be able to run the setup channel without a
/// plaintext data key anywhere on disk (the Phase 0 shortcut this phase removes).
/// </summary>
public sealed class ServerPaths
{
    public string DataDirectory { get; }
    public string DatabasePath { get; }
    public string KeysDirectory { get; }
    public string PkiDirectory { get; }
    public string BackupsDirectory { get; }
    public string KeyVaultPath { get; }
    public string LegacyDataKeyPath { get; }
    public string IpcTokenPath { get; }
    public string SigningKeyPath { get; }
    public string SigningPublicKeyPath { get; }
    public string ServerIdPath { get; }
    public string ServerId { get; private set; } = "";

    private ServerPaths(ServerOptions options)
    {
        DataDirectory = options.DataDirectory;
        DatabasePath = Path.Combine(DataDirectory, "data", "ideal.db");
        KeysDirectory = Path.Combine(DataDirectory, "keys");
        PkiDirectory = Path.Combine(KeysDirectory, "pki");
        BackupsDirectory = Path.Combine(DataDirectory, "backups");
        KeyVaultPath = Path.Combine(KeysDirectory, KeyVaultFile.FileName);
        LegacyDataKeyPath = Path.Combine(KeysDirectory, "dek.bin");
        IpcTokenPath = Path.Combine(KeysDirectory, "ipc.token");
        SigningKeyPath = Path.Combine(KeysDirectory, "update-signing.key");
        SigningPublicKeyPath = Path.Combine(KeysDirectory, "update-signing.pub");
        ServerIdPath = Path.Combine(KeysDirectory, "server-id.txt");
    }

    public static ServerPaths Create(ServerOptions options)
    {
        var paths = new ServerPaths(options);
        foreach (var directory in new[]
                 {
                     paths.DataDirectory, paths.KeysDirectory, Path.GetDirectoryName(paths.DatabasePath)!, paths.BackupsDirectory
                 })
        {
            Directory.CreateDirectory(directory);
        }

        paths.ServerId = paths.LoadOrCreateServerId();
        return paths;
    }

    public bool IsProvisioned => File.Exists(KeyVaultPath);

    /// <summary>
    /// The install-time IPC token: readable only by the service account and the installing
    /// user through the data-directory ACL. Created in setup mode too, because the setup
    /// screen is an IPC client like any other — it is not a privileged back door.
    /// </summary>
    public string EnsureIpcToken()
    {
        if (!File.Exists(IpcTokenPath))
        {
            File.WriteAllText(IpcTokenPath, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            SecureFile.RestrictPermissions(IpcTokenPath);
        }

        return File.ReadAllText(IpcTokenPath).Trim();
    }

    private string LoadOrCreateServerId()
    {
        if (File.Exists(ServerIdPath))
        {
            var existing = File.ReadAllText(ServerIdPath).Trim();
            if (existing.Length > 0) return existing;
        }

        var created = Guid.NewGuid().ToString("N")[..12];
        File.WriteAllText(ServerIdPath, created);
        return created;
    }
}
