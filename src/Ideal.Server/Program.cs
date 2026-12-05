using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ideal.Backup;
using Ideal.Contracts;
using Ideal.Data;
using Ideal.Security;
using Ideal.Sync;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Ideal.Server;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var mode = args.FirstOrDefault(a => a.StartsWith("--", StringComparison.Ordinal));
        var options = ServerOptions.FromEnvironment();
        var logDirectory = Path.Combine(options.DataDirectory, "logs");
        Directory.CreateDirectory(logDirectory);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.Console()
            .WriteTo.File(Path.Combine(logDirectory, "server-.log"),
                rollingInterval: RollingInterval.Day, fileSizeLimitBytes: 20 * 1024 * 1024,
                retainedFileCountLimit: 10, rollOnFileSizeLimit: true)
            .CreateLogger();

        try
        {
            return mode switch
            {
                // Driven by the installer and updater: migrate deterministically, then exit.
                "--migrate" => RunMigrate(options),
                "--healthcheck" => RunHealthCheck(options),
                "--provision" => RunProvision(options, args),
                _ => await RunServerAsync(options, args).ConfigureAwait(false)
            };
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "IDEAL Server a échoué au démarrage");
            return 1;
        }
        finally
        {
            await Log.CloseAndFlushAsync().ConfigureAwait(false);
        }
    }

    private static int RunMigrate(ServerOptions options)
    {
        using var bootstrap = ServerBootstrap.Initialize(options);
        using var connection = bootstrap.Factory.Open();
        var applied = Migrations.Migrate(connection);
        Log.Information("Migrations appliquées : {Applied}", applied.Count == 0 ? "aucune" : string.Join(",", applied));
        return 0;
    }

    private static int RunHealthCheck(ServerOptions options)
    {
        try
        {
            using var bootstrap = ServerBootstrap.Initialize(options);
            if (!bootstrap.Factory.CanOpenWithKey()) return 2;
            var service = new DocumentService(bootstrap.Factory);
            var payload = JsonSerializer.Serialize(new
            {
                status = "ok",
                version = "0.1.0",
                documents = service.Count(),
                schemaVersion = Migrations.CurrentVersion
            }, IpcFraming.JsonOptions);
            Console.WriteLine(payload);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 3;
        }
    }

    /// <summary>First-run provisioning used by the Phase 0 harness and tests.</summary>
    private static int RunProvision(ServerOptions options, string[] args)
    {
        using var bootstrap = ServerBootstrap.Initialize(options);
        var passphrase = args.FirstOrDefault(a => a.StartsWith("--passphrase="))?["--passphrase=".Length..] ?? "ideal-phase0-passphrase";
        // Must wrap the server's actual DEK, never a new random one.
        var vault = KeyVault.WrapExisting(bootstrap.Dek, passphrase);

        var vaultPath = Path.Combine(bootstrap.KeysDirectory, "keyvault.bin");
        using (var fs = File.Create(vaultPath))
        using (var w = new BinaryWriter(fs))
        {
            // Length-prefixed so a replacement PC can read each wrap independently.
            var passWrap = vault.PassphraseWrap.ToBytes();
            var recWrap = vault.RecoveryWrap.ToBytes();
            w.Write(passWrap.Length);
            w.Write(passWrap);
            w.Write(recWrap.Length);
            w.Write(recWrap);
        }
        ServerBootstrap.RestrictPermissions(vaultPath);
        File.WriteAllBytes(Path.Combine(bootstrap.KeysDirectory, "update-signing.pub"), bootstrap.Signer.ExportPublicKey());

        var recoveryFile = Path.Combine(bootstrap.KeysDirectory, "recovery-code.txt");
        File.WriteAllText(recoveryFile, vault.RecoveryCode);
        ServerBootstrap.RestrictPermissions(recoveryFile);

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            deviceCertificate = bootstrap.ExportProbeDeviceCertificate(),
            serverFingerprint = bootstrap.ExportPinnedServerFingerprint(),
            recoveryCodeFile = recoveryFile,
            dataDirectory = bootstrap.DataDirectory
        }, IpcFraming.JsonOptions));
        return 0;
    }

    private static async Task<int> RunServerAsync(ServerOptions options, string[] args)
    {
        var bootstrap = ServerBootstrap.Initialize(options);
        var documents = new DocumentService(bootstrap.Factory);
        var state = new ServerState
        {
            ServerId = bootstrap.ServerId,
            HttpsPort = options.Port,
            DataDirectory = bootstrap.DataDirectory,
            DocumentCount = documents.Count(),
            DeviceCount = documents.CountDevices()
        };

        var backups = new BackupManager(bootstrap.Factory, bootstrap.BackupsDirectory, bootstrap.ServerId, bootstrap.Signer);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });

        builder.Host.UseSerilog();
        if (OperatingSystem.IsWindows())
        {
            // Real Windows service integration; a no-op on Linux so the same binary runs in CI.
            builder.Services.AddWindowsService(o => o.ServiceName = "IDEALServer");
        }

        builder.WebHost.ConfigureKestrel(k =>
        {
            k.ListenAnyIP(options.Port, listen => listen.UseHttps(https =>
            {
                https.ServerCertificate = bootstrap.Pki.Server;
                // AllowCertificate + explicit middleware keeps /v1/health anonymous while
                // every data endpoint requires a CA-signed device certificate.
                https.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
                https.ClientCertificateValidation = (cert, _, _) => bootstrap.Pki.ValidateDeviceCertificate(cert);
            }));
        });

        var syncService = new SyncService(documents);
        var info = new ServerRuntimeInfo(bootstrap.ServerId, options.ServerName, "0.1.0");

        builder.Services.AddSingleton(bootstrap);
        builder.Services.AddSingleton(state);
        builder.Services.AddSingleton(documents);
        builder.Services.AddSingleton(backups);
        builder.Services.AddSingleton(syncService);

        var app = builder.Build();

        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value ?? "";
            if (path.StartsWith("/v1/health", StringComparison.Ordinal) || path == "/")
            {
                await next();
                return;
            }

            var cert = await ctx.Connection.GetClientCertificateAsync();
            if (!bootstrap.Pki.ValidateDeviceCertificate(cert))
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await ctx.Response.WriteAsJsonAsync(new
                {
                    code = ErrorCodes.Unauthorized,
                    message = "Certificat d'appareil requis ou invalide."
                });
                return;
            }

            await next();
        });

        app.MapGet("/", () => Results.Ok(new { name = "IDEAL Server", version = "0.1.0", protocol = Protocol.Version }));
        app.MapSyncEndpoints(syncService, bootstrap.Pki, info, ts =>
        {
            state.LastSyncAtUtc = ts;
            state.DocumentCount = documents.Count();
            state.DeviceCount = documents.CountDevices();
        });

        // IPC token: install-time secret, readable only by the service account and the installer.
        var tokenPath = Path.Combine(bootstrap.KeysDirectory, "ipc.token");
        if (!File.Exists(tokenPath))
        {
            File.WriteAllText(tokenPath, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            ServerBootstrap.RestrictPermissions(tokenPath);
        }

        var ipcToken = File.ReadAllText(tokenPath);
        var ipc = new IpcServer(state, documents,
            () => Encoding.UTF8.GetBytes(ipcToken),
            method => method == "create" ? Task.FromResult<object?>(RunBackup(backups, state, bootstrap)) : Task.FromResult<object?>(null),
            app.Services.GetRequiredService<ILogger<IpcServer>>());

        var backupScheduler = new BackupScheduler(backups, state, bootstrap, options.BackupRetention,
            app.Services.GetRequiredService<ILogger<BackupScheduler>>());

        var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();

        var ipcTask = ipc.RunAsync(lifetime.ApplicationStopping);
        backupScheduler.Start();

        Log.Information("IDEAL Server {Version} — serveur {ServerId} sur le port {Port}, données {Data}",
            "0.1.0", bootstrap.ServerId, options.Port, bootstrap.DataDirectory);
        Log.Information("Empreinte du certificat serveur : {Fingerprint}", bootstrap.ExportPinnedServerFingerprint());

        await app.StartAsync().ConfigureAwait(false);

        // Announce readiness in a machine-readable line for the harness.
        Console.WriteLine("IDEAL_SERVER_READY " + JsonSerializer.Serialize(new
        {
            port = options.Port,
            serverId = bootstrap.ServerId,
            dataDirectory = bootstrap.DataDirectory,
            fingerprint = bootstrap.ExportPinnedServerFingerprint(),
            pid = Environment.ProcessId
        }, IpcFraming.JsonOptions));

        await app.WaitForShutdownAsync().ConfigureAwait(false);
        await backupScheduler.StopAsync().ConfigureAwait(false);
        try { await ipcTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        return 0;
    }

    private static object RunBackup(BackupManager backups, ServerState state, ServerBootstrap bootstrap)
    {
        var outcome = backups.Create(bootstrap.Dek, "manual");
        backups.ApplyRetention(30);
        state.LastBackupFile = outcome.File;
        state.LastBackupAtUtc = outcome.Manifest.CreatedAtUtc;
        state.LastBackupState = outcome.Verified ? "réussie et vérifiée" : "non vérifiée";

        return new BackupResultDto
        {
            File = outcome.File,
            Sha256 = outcome.Sha256,
            SizeBytes = outcome.SizeBytes,
            CreatedAtUtc = outcome.Manifest.CreatedAtUtc,
            DocumentCount = outcome.Manifest.DocumentCount,
            Verified = outcome.Verified
        };
    }
}
