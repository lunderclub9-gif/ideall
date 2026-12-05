using System.Security.Cryptography;
using System.Text.Json;
using Ideal.Contracts;
using Ideal.Data;
using Ideal.Security;

namespace Ideal.Server;

public sealed class ServerOptions
{
    public string DataDirectory { get; init; } = DefaultDataDirectory();
    public int Port { get; init; } = 8443;
    public string ServerName { get; init; } = Environment.MachineName;
    public int BackupRetention { get; init; } = 30;

    public static string DefaultDataDirectory()
    {
        var env = Environment.GetEnvironmentVariable("IDEAL_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(env)) return env;

        return OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "IDEAL")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ideal");
    }

    public static ServerOptions FromEnvironment() => new()
    {
        DataDirectory = DefaultDataDirectory(),
        Port = int.TryParse(Environment.GetEnvironmentVariable("IDEAL_PORT"), out var p) ? p : 8443,
        BackupRetention = int.TryParse(Environment.GetEnvironmentVariable("IDEAL_BACKUP_RETENTION"), out var r) ? r : 30
    };
}

/// <summary>
/// Everything the process needs to run: data directory, database factory, PKI, signing key.
///
/// PHASE 0 KEY HANDLING — deliberately provisional: the DEK is a random 32-byte file
/// protected by filesystem permissions only (0600 on Linux, ACL on Windows). The
/// passphrase/recovery wraps of spec v2 §7.2 exist in Ideal.Security and are unit-tested,
/// but wiring them to the first-run setup screen is Phase 1 work. This must not ship.
/// </summary>
public sealed class ServerBootstrap : IDisposable
{
    public string DataDirectory { get; }
    public string DatabasePath { get; }
    public string KeysDirectory { get; }
    public string BackupsDirectory { get; }
    public byte[] Dek { get; }
    public DatabaseFactory Factory { get; }
    public LocalPki Pki { get; }
    public Ed25519Signer Signer { get; }
    public string ServerId { get; }

    private ServerBootstrap(ServerOptions options, byte[] dek, LocalPki pki, Ed25519Signer signer)
    {
        DataDirectory = options.DataDirectory;
        DatabasePath = Path.Combine(options.DataDirectory, "data", "ideal.db");
        KeysDirectory = Path.Combine(options.DataDirectory, "keys");
        BackupsDirectory = Path.Combine(options.DataDirectory, "backups");
        Dek = dek;
        Factory = new DatabaseFactory(DatabasePath, dek);
        Pki = pki;
        Signer = signer;
        ServerId = LoadOrCreateServerId();
    }

    public static ServerBootstrap Initialize(ServerOptions options)
    {
        var dataDir = options.DataDirectory;
        var keysDir = Path.Combine(dataDir, "keys");
        var dbDir = Path.Combine(dataDir, "data");
        var backups = Path.Combine(dataDir, "backups");
        foreach (var dir in new[] { dataDir, keysDir, dbDir, backups })
            Directory.CreateDirectory(dir);

        var dekPath = Path.Combine(keysDir, "dek.bin");
        byte[] dek;
        if (File.Exists(dekPath))
        {
            dek = File.ReadAllBytes(dekPath);
            if (dek.Length != 32) throw new InvalidOperationException("Corrupt data key file.");
        }
        else
        {
            dek = RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(dekPath, dek);
            RestrictPermissions(dekPath);
        }

        var pkiDir = Path.Combine(keysDir, "pki");
        LocalPki pki;
        if (File.Exists(Path.Combine(pkiDir, "ca.pfx")))
        {
            pki = LocalPki.Load(pkiDir);
        }
        else
        {
            var serverId = Guid.NewGuid().ToString("N")[..12];
            pki = LocalPki.Create(serverId);
            pki.Save(pkiDir);
            File.WriteAllText(Path.Combine(keysDir, "server-id.txt"), serverId);
        }

        var signerPath = Path.Combine(keysDir, "update-signing.key");
        Ed25519Signer signer;
        if (File.Exists(signerPath))
        {
            signer = Ed25519Signer.FromSeed(File.ReadAllBytes(signerPath));
        }
        else
        {
            signer = Ed25519Signer.Create();
            File.WriteAllBytes(signerPath, signer.ExportSeed());
            RestrictPermissions(signerPath);
        }

        var bootstrap = new ServerBootstrap(options, dek, pki, signer);
        Migrations.Migrate(bootstrap.Factory);
        return bootstrap;
    }

    private string LoadOrCreateServerId()
    {
        var path = Path.Combine(KeysDirectory, "server-id.txt");
        if (File.Exists(path)) return File.ReadAllText(path).Trim();
        var id = Guid.NewGuid().ToString("N")[..12];
        File.WriteAllText(path, id);
        return id;
    }

    /// <summary>Exports a device certificate + key so the Phase 0 sync probe can present mTLS.</summary>
    public string ExportProbeDeviceCertificate(string deviceId = "probe-device-0001")
    {
        var path = Path.Combine(KeysDirectory, "probe-device.pfx");
        if (!File.Exists(path))
        {
            using var cert = Pki.IssueDeviceCertificate(deviceId, "Sonde de synchronisation");
            File.WriteAllBytes(path, cert.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx));
            RestrictPermissions(path);
        }
        return path;
    }

    public string ExportPinnedServerFingerprint() => LocalPki.Fingerprint(Pki.Server);

    public static void RestrictPermissions(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        catch (IOException) { }
    }

    public void Dispose()
    {
        Signer.Dispose();
        CryptographicOperations.ZeroMemory(Dek);
    }

    public string StatusJson(ServerStatusDto status) => JsonSerializer.Serialize(status, IpcFraming.JsonOptions);
}
