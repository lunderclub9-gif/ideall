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
using Microsoft.Extensions.Logging.Abstractions;
using Serilog;

namespace Ideal.Server;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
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

        var mode = args.FirstOrDefault(a => a.StartsWith("--", StringComparison.Ordinal)) ?? "";

        try
        {
            return mode switch
            {
                // Driven by the installer, the updater and the harness.
                "--migrate" => RunMigrate(options),
                "--verify-backup" => RunVerifyBackup(options,args),
                "--restore-backup" => RunRestoreBackup(options,args),
                "--healthcheck" => RunHealthCheck(options),
                "--setup-status" => RunSetupStatus(options),
                "--provision" => RunProvision(options, args),
                _ => await RunAsync(options, args).ConfigureAwait(false)
            };
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, Strings.IDEAL_Server_a__chou__au_d_marrage_22);
            return 1;
        }
        finally
        {
            await Log.CloseAndFlushAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Starts in first-run mode when there is no keyvault, and switches to the real server
    /// in the same process once provisioning succeeds — so the Windows service never has to
    /// be restarted (or left stopped) between setup and normal operation.
    /// </summary>
    private static async Task<int> RunAsync(ServerOptions options, string[] args)
    {
        while (true)
        {
            var paths = ServerPaths.Create(options);
            if (!paths.IsProvisioned)
            {
                if (!await RunSetupModeAsync(paths).ConfigureAwait(false)) return 0;
                continue;
            }

            return await RunServerAsync(options, args, paths).ConfigureAwait(false);
        }
    }

    private static async Task<bool> RunSetupModeAsync(ServerPaths paths)
    {
        var token = paths.EnsureIpcToken();
        var (protector, warning) = DataKeyProtectors.CreateDefault();
        if (warning is not null) Log.Warning("{Warning}", warning);
        if (protector is null)
            Log.Warning(Strings.Protection_machine_indisponible___la_con_23);

        using var loggerFactory = LoggerFactory.Create(b => b.AddSerilog(Log.Logger, dispose: false));
        using var setup = new SetupService(paths, protector, loggerFactory.CreateLogger<SetupService>());

        var state = new ServerState
        {
            ServerId = paths.ServerId,
            HttpsPort = 0,
            DataDirectory = paths.DataDirectory,
            SetupState = "unprovisioned",
            DatabaseState = "en attente de configuration"
        };

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        setup.Provisioned += cts.Cancel;

        var ipc = new IpcServer(state, null, () => Encoding.UTF8.GetBytes(token),
            _ => Task.FromResult<object?>(null), NullLogger<IpcServer>.Instance, setup);

        Console.WriteLine("IDEAL_SERVER_SETUP_REQUIRED " + JsonSerializer.Serialize(new
        {
            serverId = paths.ServerId,
            dataDirectory = paths.DataDirectory,
            machineProtection = protector?.Name ?? "aucune"
        }, IpcFraming.JsonOptions));

        await ipc.RunAsync(cts.Token).ConfigureAwait(false);
        return setup.IsProvisioned;
    }

    private static int RunVerifyBackup(ServerOptions options,string[] args)
    {
        if(args.Length<2||string.IsNullOrWhiteSpace(args[1])){Console.Error.WriteLine("Usage: Ideal.Server --verify-backup <file.idealbackup>");return 64;}
        using var bootstrap=ServerBootstrap.Open(options);
        using var backups=new BackupManager(bootstrap.Factory,bootstrap.BackupsDirectory,bootstrap.ServerId,bootstrap.Signer,Path.Combine(bootstrap.DataDirectory,"blobs"));
        var result=backups.VerifyRestore(Path.GetFullPath(args[1]),bootstrap.Dek,bootstrap.Signer.ExportPublicKey());
        Console.WriteLine(JsonSerializer.Serialize(new{ok=result.Ok,error=result.Error,documents=result.DocumentCount,changes=result.ChangeCount,createdAtUtc=result.Manifest?.CreatedAtUtc},IpcFraming.JsonOptions));
        return result.Ok?0:5;
    }

    private static int RunRestoreBackup(ServerOptions options,string[] args)
    {
        if(args.Length<3||args[2]!="--confirm-restore")
        {
            Console.Error.WriteLine("Restore is destructive. Stop IDEALServer and pass --confirm-restore after a verified backup.");
            return 64;
        }
        if(args.Length<2||string.IsNullOrWhiteSpace(args[1])){Console.Error.WriteLine("Usage: Ideal.Server --restore-backup <file.idealbackup> --confirm-restore");return 64;}
        using var bootstrap=ServerBootstrap.Open(options);
        using var backups=new BackupManager(bootstrap.Factory,bootstrap.BackupsDirectory,bootstrap.ServerId,bootstrap.Signer,Path.Combine(bootstrap.DataDirectory,"blobs"));
        var result=backups.Restore(Path.GetFullPath(args[1]),bootstrap.Dek,bootstrap.Signer.ExportPublicKey());
        Console.WriteLine(JsonSerializer.Serialize(new{ok=result.Ok,error=result.Error,documents=result.DocumentCount,changes=result.ChangeCount,safetyCopyPath=result.SafetyCopyPath},IpcFraming.JsonOptions));
        return result.Ok?0:5;
    }

    private static int RunMigrate(ServerOptions options)
    {
        if (!ServerPaths.Create(options).IsProvisioned) return SetupRequired();
        using var bootstrap = ServerBootstrap.Open(options);
        using var connection = bootstrap.Factory.Open();
        var applied = Migrations.Migrate(connection);
        Log.Information("Migrations appliquees : {Applied}", applied.Count == 0 ? "aucune" : string.Join(",", applied));
        return 0;
    }

    private static int RunHealthCheck(ServerOptions options)
    {
        try
        {
            if (!ServerPaths.Create(options).IsProvisioned) return SetupRequired();

            using var bootstrap = ServerBootstrap.Open(options);
            if (!bootstrap.Factory.CanOpenWithKey()) return 2;

            var service = new DocumentService(bootstrap.Factory);
            var payload = JsonSerializer.Serialize(new
            {
                status = "ok",
                version = "0.1.0",
                setupState = "ready",
                documents = service.Count(),
                schemaVersion = Migrations.CurrentVersion
            }, IpcFraming.JsonOptions);
            Console.WriteLine(payload);
            return 0;
        }
        catch (ServerLockedException ex)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { status = "locked", error = ex.Message }, IpcFraming.JsonOptions));
            return 4;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 3;
        }
    }

    private static int RunSetupStatus(ServerOptions options)
    {
        var paths = ServerPaths.Create(options);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            state = paths.IsProvisioned ? "ready" : "unprovisioned",
            serverId = paths.ServerId,
            dataDirectory = paths.DataDirectory,
            keyVault = paths.KeyVaultPath,
            legacyPlaintextKey = File.Exists(paths.LegacyDataKeyPath)
        }, IpcFraming.JsonOptions));
        return 0;
    }

    private static int SetupRequired()
    {
        Console.WriteLine(JsonSerializer.Serialize(new { status = "setup-required" }, IpcFraming.JsonOptions));
        return 3;
    }

    /// <summary>
    /// Non-interactive provisioning for automation and CI. The passphrase is read from a
    /// file, never from the command line (a command line is visible to every local process).
    /// The recovery code is written to a 0600 file which the caller must protect; the desktop
    /// setup screen is the interactive path.
    /// </summary>
    private static int RunProvision(ServerOptions options, string[] args)
    {
        string Arg(string name) =>
            args.FirstOrDefault(a => a.StartsWith("--" + name + "=", StringComparison.Ordinal))
                ?[("--" + name + "=").Length..] ?? "";

        var passphraseFile = Arg("passphrase-file");
        var recoveryOut = Arg("recovery-out");
        if (passphraseFile.Length == 0 || recoveryOut.Length == 0)
        {
            Console.Error.WriteLine("Usage: --provision --passphrase-file=<fichier> --recovery-out=<fichier>");
            return 2;
        }

        var paths = ServerPaths.Create(options);
        if (paths.IsProvisioned)
        {
            Console.Error.WriteLine(Strings.ERREUR__IDEAL_est_d_j__configur__sur_ce_24);
            return 2;
        }

        var passphrase = File.ReadAllText(passphraseFile).TrimEnd('\r', '\n');
        var (protector, warning) = DataKeyProtectors.CreateDefault();
        if (warning is not null) Log.Warning("{Warning}", warning);

        using var loggerFactory = LoggerFactory.Create(b => b.AddSerilog(Log.Logger, dispose: false));
        using var setup = new SetupService(paths, protector, loggerFactory.CreateLogger<SetupService>());

        var begin = setup.Begin(passphrase, passphrase, out var beginError);
        if (begin is null)
        {
            Console.Error.WriteLine("ERREUR: " + beginError);
            return 2;
        }

        // The confirmation step is satisfied with the generated code: automation cannot read
        // it off a screen, and the point of the step (a human kept a copy) does not apply.
        if (!setup.Confirm(begin.SetupId, begin.RecoveryCode, out var confirmError))
        {
            Console.Error.WriteLine("ERREUR: " + confirmError);
            return 2;
        }

        var fullPath = Path.GetFullPath(recoveryOut);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, begin.RecoveryCode + Environment.NewLine);
        SecureFile.RestrictPermissions(fullPath);

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            ok = true,
            serverId = paths.ServerId,
            dataDirectory = paths.DataDirectory,
            recoveryCodeFile = fullPath,
            adoptedLegacyKey = begin.AdoptsLegacyKey
        }, IpcFraming.JsonOptions));
        return 0;
    }

    private static async Task<int> RunServerAsync(ServerOptions options, string[] args, ServerPaths paths)
    {
        var bootstrap = ServerBootstrap.Open(options);
        var documents = new DocumentService(bootstrap.Factory);
        var clients = new ClientService(bootstrap.Factory);
        var suppliers = new SupplierService(bootstrap.Factory);
        var employees = new EmployeeService(bootstrap.Factory);
        var sites = new ConstructionSiteService(bootstrap.Factory);
        var projects = new ProjectService(bootstrap.Factory);
        var blobs = new BlobStore(bootstrap.Factory, bootstrap.DataDirectory, bootstrap.Dek);
        var entityAttachments = new EntityAttachmentService(bootstrap.Factory, blobs);
        var contracts = new ContractService(bootstrap.Factory);
        var finance = new InvoiceFinancialService(bootstrap.Factory);
        var fleet = new FleetAssetService(bootstrap.Factory);
        var calendar = new CalendarService(bootstrap.Factory);
        var tasks = new TaskService(bootstrap.Factory);
        var state = new ServerState
        {
            ServerId = bootstrap.ServerId,
            HttpsPort = options.Port,
            ServerHost = $"ideal-{bootstrap.ServerId}.local",
            ServerCertificateFingerprint = LocalPki.Fingerprint(bootstrap.Pki.Server),
            DataDirectory = bootstrap.DataDirectory,
            DocumentCount = documents.Count(),
            DeviceCount = documents.CountDevices(),
            SetupState = "ready"
        };

        var backups = new BackupManager(bootstrap.Factory, bootstrap.BackupsDirectory, bootstrap.ServerId, bootstrap.Signer, Path.Combine(bootstrap.DataDirectory, "blobs"));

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
        var pairing = new PairingService(bootstrap.Pki, documents,
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger<PairingService>());

        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value ?? "";
            if (path.StartsWith("/v1/health", StringComparison.Ordinal) || path == "/" || path == "/v1/pair/claim")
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
        app.MapPost("/v1/pair/claim", (PairClaimRequest request) =>
        {
            var result = pairing.Claim(request.PairingId, request.Code, request.Sas, request.DeviceName, out var error);
            if (result is null) return Results.Unauthorized();
            result.CaCertificateBase64 = Convert.ToBase64String(bootstrap.Pki.Ca.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Cert));
            result.ServerFingerprint = LocalPki.Fingerprint(bootstrap.Pki.Server);
            result.ServerHost = $"ideal-{bootstrap.ServerId}.local";
            result.ServerPort = options.Port;
            result.ServerId = bootstrap.ServerId;
            return Results.Ok(result);
        });
        app.MapSyncEndpoints(syncService, bootstrap.Pki, info, ts =>
        {
            state.LastSyncAtUtc = ts;
            state.DocumentCount = documents.Count();
            state.DeviceCount = documents.CountDevices();
        });

        // Phase 0/1 sync probe: a device certificate issued without pairing. The pairing flow
        // replaces this in Phase 5, and the switch is off unless the harness asks for it.
        if (Environment.GetEnvironmentVariable("IDEAL_SYNC_PROBE") == "1")
        {
            bootstrap.ExportProbeDeviceCertificate();
            Log.Warning(Strings.Certificat_de_sonde_g_n_r___IDEAL_SYNC_P_25);
        }

        var ipcToken = paths.EnsureIpcToken();
        var ipc = new IpcServer(state, documents,
            () => Encoding.UTF8.GetBytes(ipcToken),
            method => method == "create" ? Task.FromResult<object?>(RunBackup(backups, state, bootstrap)) : Task.FromResult<object?>(null),
            app.Services.GetRequiredService<ILogger<IpcServer>>(),
            null,
            pairing,
            clients,
            suppliers,
            employees,
            sites,
            projects,
            entityAttachments,
            contracts,
            finance,
            fleet,
            calendar,
            tasks);

        var backupScheduler = new BackupScheduler(backups, state, bootstrap, options.BackupRetention,
            app.Services.GetRequiredService<ILogger<BackupScheduler>>());
        var reminderScheduler = new ReminderScheduler(calendar,
            app.Services.GetRequiredService<ILogger<ReminderScheduler>>());

        var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();

        var ipcTask = ipc.RunAsync(lifetime.ApplicationStopping);
        backupScheduler.Start();
        reminderScheduler.Start();

        Log.Information("IDEAL Server {Version} — serveur {ServerId} sur le port {Port}, donnees {Data}",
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
        await reminderScheduler.StopAsync().ConfigureAwait(false);
        try { await ipcTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        return 0;
    }

    private static object RunBackup(BackupManager backups, ServerState state, ServerBootstrap bootstrap)
    {
        var outcome = backups.Create(bootstrap.Dek, "manual");
        backups.ApplyRetention(TimeSpan.FromDays(30));
        state.LastBackupFile = outcome.File;
        state.LastBackupAtUtc = outcome.Manifest.CreatedAtUtc;
        state.LastBackupState = outcome.Verified ? Strings.r_ussie_et_v_rifi_e_10 : Strings.non_v_rifi_e_26;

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


public sealed record PairClaimRequest(string PairingId,string Code,string Sas,string? DeviceName);
