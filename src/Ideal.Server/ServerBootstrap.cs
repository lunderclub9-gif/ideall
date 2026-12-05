using Ideal.Contracts;
using System.Security.Cryptography;
using Ideal.Backup;
using Ideal.Data;
using Ideal.Security;
using Serilog;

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

/// <summary>The vault exists but this machine cannot unwrap the data key.</summary>
public sealed class ServerLockedException(string message) : Exception(message);

/// <summary>
/// Everything the provisioned process needs: data key, database factory, PKI, signing key.
///
/// Phase 1: the data key is ONLY ever obtained by unwrapping <c>keyvault.bin</c> with the
/// machine protector (DPAPI on Windows). The Phase 0 plaintext <c>dek.bin</c> is gone; if a
/// Phase 0 install still has one, setup adopts that key and deletes the file once wrapped.
/// </summary>
public sealed class ServerBootstrap : IDisposable
{
    public ServerPaths Paths { get; }
    public string DataDirectory => Paths.DataDirectory;
    public string DatabasePath => Paths.DatabasePath;
    public string KeysDirectory => Paths.KeysDirectory;
    public string BackupsDirectory => Paths.BackupsDirectory;
    public byte[] Dek { get; }
    public DatabaseFactory Factory { get; }
    public LocalPki Pki { get; }
    public Ed25519Signer Signer { get; }
    public string ServerId => Paths.ServerId;

    private ServerBootstrap(ServerPaths paths, byte[] dek, LocalPki pki, Ed25519Signer signer)
    {
        Paths = paths;
        Dek = dek;
        Factory = new DatabaseFactory(paths.DatabasePath, dek);
        Pki = pki;
        Signer = signer;
    }

    public static ServerBootstrap Open(ServerOptions options)
    {
        var paths = ServerPaths.Create(options);
        if (!paths.IsProvisioned)
            throw new InvalidOperationException(Strings.IDEAL_n_est_pas_configur____le_service_d_27);

        var vault = KeyVaultFile.Load(paths.KeyVaultPath);
        var (protector, warning) = DataKeyProtectors.CreateDefault();
        if (warning is not null) Log.Warning("{Warning}", warning);
        if (protector is null)
            throw new ServerLockedException(Strings.Aucune_protection_machine_disponible_pou_28);

        var dek = vault.UnlockWithMachine(protector)
                  ?? throw new ServerLockedException(
                      Strings.La_cl__de_donn_es_ne_peut_pas__tre_d_ver_29);

        Ed25519Signer signer;
        if (File.Exists(paths.SigningKeyPath))
        {
            signer = Ed25519Signer.FromSeed(File.ReadAllBytes(paths.SigningKeyPath));
        }
        else
        {
            signer = Ed25519Signer.Create();
            var seed = signer.ExportSeed();
            File.WriteAllBytes(paths.SigningKeyPath, seed);
            SecureFile.RestrictPermissions(paths.SigningKeyPath);
            CryptographicOperations.ZeroMemory(seed);
        }

        if (!File.Exists(paths.SigningPublicKeyPath))
            File.WriteAllBytes(paths.SigningPublicKeyPath, signer.ExportPublicKey());

        LocalPki pki;
        if (File.Exists(Path.Combine(paths.PkiDirectory, "ca.pfx")))
        {
            pki = LocalPki.Load(paths.PkiDirectory);
        }
        else
        {
            // Restored data without the PKI (a partial backup): devices will have to re-pair.
            Log.Warning(Strings.Autorit__de_certification_absente___r_g_30);
            pki = LocalPki.Create(paths.ServerId);
            pki.Save(paths.PkiDirectory);
        }

        var factory = new DatabaseFactory(paths.DatabasePath, dek);

        // Pre-migration backup (spec v2 §4.7): taken before any migration runs.
        if (File.Exists(paths.DatabasePath))
        {
            try
            {
                var preBackup = new BackupManager(factory, paths.BackupsDirectory, paths.ServerId, signer, Path.Combine(paths.DataDirectory, "blobs"));
                preBackup.Create(dek, "pre-migration");
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Sauvegarde pre-migration impossible.");
            }
        }

        Migrations.Migrate(factory);

        var bootstrap = new ServerBootstrap(paths, dek, pki, signer);
        // Replace bootstrap factory? ServerBootstrap creates its own factory; ensure migration applied there too (idempotent).
        Migrations.Migrate(bootstrap.Factory);
        return bootstrap;
    }

    /// <summary>Exports a device certificate + key so the sync probe can present mTLS. Phase 5 replaces this with the pairing flow.</summary>
    public string ExportProbeDeviceCertificate(string deviceId = "probe-device-0001")
    {
        var path = Path.Combine(KeysDirectory, "probe-device.pfx");
        if (!File.Exists(path))
        {
            using var cert = Pki.IssueDeviceCertificate(deviceId, "Sonde de synchronisation");
            File.WriteAllBytes(path, cert.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx));
            SecureFile.RestrictPermissions(path);
        }

        return path;
    }

    public string ExportPinnedServerFingerprint() => LocalPki.Fingerprint(Pki.Server);

    public void Dispose()
    {
        Signer.Dispose();
        CryptographicOperations.ZeroMemory(Dek);
    }
}
