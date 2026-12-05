using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ideal.Contracts;
using Ideal.Ipc;

namespace Ideal.Client;

/// <summary>
/// Phase 0 verification harness. Two jobs:
///   1. IPC commands (status, list, backup) — proves the desktop channel.
///   2. sync-probe — performs a real mTLS handshake against the server, pushes operations,
///      pulls changes back and asserts the round-trip. This is the "one TLS sync round-trip"
///      exit criterion, exercised with the same protocol the Android client will implement.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            if (args.Length == 0) return Usage();

            return args[0] switch
            {
                "status" => await StatusAsync().ConfigureAwait(false),
                "list" => await ListAsync().ConfigureAwait(false),
                "backup" => await BackupAsync().ConfigureAwait(false),
                "echo" => await EchoAsync(args).ConfigureAwait(false),
                "sync-probe" => await SyncProbeAsync(args).ConfigureAwait(false),
                "restore" => Restore(args),
                "setup-status" => await SetupStatusAsync().ConfigureAwait(false),
                "setup-begin" => await SetupBeginAsync(args).ConfigureAwait(false),
                "setup-confirm" => await SetupConfirmAsync(args).ConfigureAwait(false),
                "selftest-crypto" => SelfTestCrypto(),
                _ => Usage()
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERREUR: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    private static int Usage()
    {
        Console.WriteLine("""
            IDEAL Phase 0 harness
              status                     État du serveur via IPC
              list                       Liste des documents via IPC
              backup                     Crée une sauvegarde via IPC
              echo <texte>               Test de l'IPC
              sync-probe <pfx> <pin> [baseUrl]   Aller-retour TLS complet
              setup-status               État de la configuration initiale (IPC)
              setup-begin <fichier-phrase> <fichier-code>   Prépare la configuration
              setup-confirm <setupId> <fichier-code>        Confirme le code de récupération
              selftest-crypto            Vérifie chiffrement base + sauvegarde + signature
            """);
        return 0;
    }

    private static async Task<int> StatusAsync()
    {
        using var client = new IpcClient();
        await client.ConnectAsync();
        var status = await client.StatusAsync();
        Console.WriteLine(JsonSerializer.Serialize(status, new JsonSerializerOptions(IpcFraming.JsonOptions) { WriteIndented = true }));
        return 0;
    }

    private static async Task<int> ListAsync()
    {
        using var client = new IpcClient();
        await client.ConnectAsync();
        var docs = await client.CallAsync<List<DocumentDto>>("document.list");
        Console.WriteLine(JsonSerializer.Serialize(docs, new JsonSerializerOptions(IpcFraming.JsonOptions) { WriteIndented = true }));
        return 0;
    }

    private static async Task<int> BackupAsync()
    {
        using var client = new IpcClient();
        await client.ConnectAsync();
        var result = await client.CallAsync<JsonNode>("backup.create");
        Console.WriteLine(result?.ToJsonString(new JsonSerializerOptions(IpcFraming.JsonOptions)) ?? "{}");
        return 0;
    }

    private static async Task<int> EchoAsync(string[] args)
    {
        using var client = new IpcClient();
        await client.ConnectAsync();
        var reply = await client.CallAsync("echo", new JsonObject { ["text"] = string.Join(' ', args.Skip(1)) });
        Console.WriteLine(reply.Result?.ToJsonString() ?? "(vide)");
        return 0;
    }

    private static async Task<int> SyncProbeAsync(string[] args)
    {
        if (args.Length < 3) return Usage();

        var pfxPath = args[1];
        var pinnedFingerprint = args[2];
        var baseUrl = args.Length > 3 ? args[3] : $"https://127.0.0.1:{Protocol.DefaultHttpsPort}";

        var deviceCert = X509CertificateLoader.LoadPkcs12FromFile(pfxPath, null, X509KeyStorageFlags.EphemeralKeySet);

        var handler = new HttpClientHandler();
        handler.ClientCertificateOptions = ClientCertificateOption.Manual;
        handler.ClientCertificates.Add(deviceCert);
        handler.ServerCertificateCustomValidationCallback = (_, cert, _, errors) =>
        {
            if (cert is null) return false;
            var fp = Convert.ToHexString(SHA256.HashData(cert.RawData));
            // Pinning only: no public CA is trusted for this connection (spec v2 §7.1).
            return string.Equals(fp, pinnedFingerprint, StringComparison.OrdinalIgnoreCase);
        };

        using var http = new HttpClient(handler) { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(20) };

        var failures = 0;
        void Check(string name, bool ok, string? detail = null)
        {
            Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {name}{(detail is null ? "" : " — " + detail)}");
            if (!ok) failures++;
        }

        // 1. health (anonymous)
        var health = await http.GetAsync("/v1/health");
        Check("health anonyme 200", health.IsSuccessStatusCode, ((int)health.StatusCode).ToString());

        // 2. handshake (mTLS)
        var handshakeResponse = await http.PostAsync("/v1/sync/handshake", null);
        var handshakeJson = await handshakeResponse.Content.ReadAsStringAsync();
        Check("handshake mTLS 200", handshakeResponse.IsSuccessStatusCode, handshakeJson);
        if (!handshakeResponse.IsSuccessStatusCode) return 1;

        var handshake = JsonSerializer.Deserialize<HandshakeDto>(handshakeJson, IpcFraming.JsonOptions)!;
        Check("version protocole", handshake.ProtocolVersion == Protocol.Version, handshake.ProtocolVersion);

        // 3. push three creates
        var run = Guid.NewGuid().ToString("N")[..8];
        var ops = Enumerable.Range(1, 3).Select(i => new PushOperation
        {
            OpId = Guid.NewGuid().ToString("N"),
            EntityType = "document",
            EntityId = Guid.NewGuid().ToString("N"),
            Op = "create",
            BaseRev = 0,
            DeviceId = "ignored-by-server",
            Title = $"Sonde {run} #{i}",
            Folder = "Sondes",
            DocType = "test",
            ClientTimeUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        }).ToList();

        var pushBody = JsonSerializer.Serialize(new { operations = ops }, IpcFraming.JsonOptions);
        var pushResponse = await http.PostAsync("/v1/sync/push", new StringContent(pushBody, System.Text.Encoding.UTF8, "application/json"));
        var pushJson = await pushResponse.Content.ReadAsStringAsync();
        Check("push 200", pushResponse.IsSuccessStatusCode, pushJson);

        var pushResult = JsonSerializer.Deserialize<PushResultDto>(pushJson, IpcFraming.JsonOptions)!;
        Check("push appliqué (3)", pushResult.Results.Count(r => r.Status == "applied") == 3,
            string.Join(",", pushResult.Results.Select(r => r.Status)));
        Check("seq attribué", pushResult.Results.All(r => r.Seq > 0), pushResult.ServerSeq.ToString());

        // 4. replay the same operations: must be idempotent, never duplicated
        var replayResponse = await http.PostAsync("/v1/sync/push",
            new StringContent(pushBody, System.Text.Encoding.UTF8, "application/json"));
        var replay = JsonSerializer.Deserialize<PushResultDto>(await replayResponse.Content.ReadAsStringAsync(), IpcFraming.JsonOptions)!;
        Check("rejeu idempotent", replay.Results.All(r => r.Status == "duplicate"),
            string.Join(",", replay.Results.Select(r => r.Status)));

        // 5. pull from cursor 0 and confirm our three documents come back
        var pullResponse = await http.GetAsync($"/v1/sync/changes?since=0&limit=500");
        var pullJson = await pullResponse.Content.ReadAsStringAsync();
        var pull = JsonSerializer.Deserialize<PullResultDto>(pullJson, IpcFraming.JsonOptions)!;
        Check("pull 200", pullResponse.IsSuccessStatusCode);
        var ids = ops.Select(o => o.EntityId).ToHashSet();
        Check("pull contient les 3 documents", pull.Changes.Count(c => ids.Contains(c.EntityId) && c.Op == "create") == 3,
            $"{pull.Changes.Count} changements, nextSeq={pull.NextSeq}");

        // 6. stale-baseRev update must be a conflict, never a silent overwrite
        var target = ops[0];
        var applied = pushResult.Results.First(r => r.OpId == target.OpId);
        var staleUpdate = new PushOperation
        {
            OpId = Guid.NewGuid().ToString("N"),
            EntityId = target.EntityId,
            Op = "update",
            BaseRev = applied.Rev + 99,
            Title = "Écrasement interdit",
            DeviceId = "ignored",
            ClientTimeUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
        var conflictResponse = await http.PostAsync("/v1/sync/push",
            new StringContent(JsonSerializer.Serialize(new { operations = new[] { staleUpdate } }, IpcFraming.JsonOptions),
                System.Text.Encoding.UTF8, "application/json"));
        var conflict = JsonSerializer.Deserialize<PushResultDto>(await conflictResponse.Content.ReadAsStringAsync(), IpcFraming.JsonOptions)!;
        Check("conflit détecté, pas d'écrasement", conflict.Results[0].Status == "conflict", conflict.Results[0].Status);

        // 7. no certificate => 401
        using var anonymous = new HttpClient(new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, c, _, _) =>
                c is not null && Convert.ToHexString(SHA256.HashData(c.RawData)) == pinnedFingerprint
        }) { BaseAddress = new Uri(baseUrl) };
        var anonymousPush = await anonymous.PostAsync("/v1/sync/push",
            new StringContent("{\"operations\":[]}", System.Text.Encoding.UTF8, "application/json"));
        Check("sans certificat => 401", (int)anonymousPush.StatusCode == 401, ((int)anonymousPush.StatusCode).ToString());

        Console.WriteLine(failures == 0 ? "SYNC_PROBE_PASS" : $"SYNC_PROBE_FAIL ({failures})");
        return failures == 0 ? 0 : 1;
    }

    private static async Task<int> SetupStatusAsync()
    {
        using var client = new IpcClient();
        await client.ConnectAsync(3000);
        var reply = await client.CallAsync("setup.status");
        if (!reply.Ok)
        {
            Console.Error.WriteLine("ERREUR: " + reply.Error);
            return 1;
        }

        Console.WriteLine(reply.Result?.ToJsonString(new JsonSerializerOptions(IpcFraming.JsonOptions) { WriteIndented = true }) ?? "{}");
        return 0;
    }

    /// <summary>Passphrase from a 0600 file, never from the command line.</summary>
    private static async Task<int> SetupBeginAsync(string[] args)
    {
        if (args.Length < 3) return Usage();

        var passphrase = File.ReadAllText(args[1]).TrimEnd('\r', '\n');
        var recoveryOut = args[2];

        using var client = new IpcClient();
        await client.ConnectAsync(5000);
        var reply = await client.CallAsync("setup.begin", new JsonObject
        {
            ["passphrase"] = passphrase,
            ["confirmation"] = passphrase
        });

        if (!reply.Ok || reply.Result is null)
        {
            Console.Error.WriteLine("ERREUR: " + reply.Error);
            return 1;
        }

        var result = reply.Result.Deserialize<SetupBeginResultDto>(IpcFraming.JsonOptions)!;
        File.WriteAllText(recoveryOut, result.RecoveryCode + Environment.NewLine);
        Ideal.Security.SecureFile.RestrictPermissions(recoveryOut);

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            setupId = result.SetupId,
            recoveryCodeFile = recoveryOut,
            adoptsLegacyKey = result.AdoptsLegacyKey
        }, IpcFraming.JsonOptions));
        return 0;
    }

    private static async Task<int> SetupConfirmAsync(string[] args)
    {
        if (args.Length < 3) return Usage();

        var setupId = args[1];
        var code = File.ReadAllText(args[2]).Trim();

        using var client = new IpcClient();
        await client.ConnectAsync(5000);
        var reply = await client.CallAsync("setup.confirm", new JsonObject
        {
            ["setupId"] = setupId,
            ["code"] = code
        });

        if (!reply.Ok)
        {
            Console.Error.WriteLine("ERREUR: " + reply.Error);
            return 1;
        }

        Console.WriteLine(reply.Result?.ToJsonString(IpcFraming.JsonOptions) ?? "{}");
        return 0;
    }

    /// <summary>
    /// Replacement-PC restore: opens a backup using ONLY the passphrase from keyvault.bin,
    /// exactly as a new machine would (no DPAPI, no old machine state).
    /// Usage: restore --backup=&lt;file&gt; --data=&lt;dir&gt; --vault=&lt;keyvault.bin&gt; --pub=&lt;update-signing.pub&gt; --passphrase=&lt;p&gt;
    /// </summary>
    private static int Restore(string[] args)
    {
        string Arg(string name) => args.FirstOrDefault(a => a.StartsWith("--" + name + "=", StringComparison.Ordinal))
            ?[("--" + name + "=").Length..] ?? "";

        var backup = Arg("backup");
        var dataDir = Arg("data");
        var vaultPath = Arg("vault");
        var publicKeyPath = Arg("pub");
        var passphrase = Arg("passphrase");

        if (backup.Length == 0 || dataDir.Length == 0 || vaultPath.Length == 0 || passphrase.Length == 0)
            return Usage();

        // A replacement PC reads the same versioned vault the server writes: slot-based, so
        // the passphrase wrap is found even when a machine or recovery slot sits beside it.
        var vault = Ideal.Security.KeyVaultFile.Load(vaultPath);
        var dek = vault.UnlockWithPassphrase(passphrase) ?? vault.UnlockWithRecovery(passphrase);
        if (dek is null)
        {
            Console.Error.WriteLine("ERREUR: phrase de passe incorrecte.");
            return 2;
        }

        var dbDir = Path.Combine(dataDir, "data");
        Directory.CreateDirectory(dbDir);
        var factory = new Ideal.Data.DatabaseFactory(Path.Combine(dbDir, "ideal.db"), dek);
        Ideal.Data.Migrations.Migrate(factory);

        using var signer = Ideal.Security.Ed25519Signer.Create();
        var manager = new Ideal.Backup.BackupManager(factory, Path.Combine(dataDir, "backups"), "restored", signer);
        var publicKey = publicKeyPath.Length > 0 ? File.ReadAllBytes(publicKeyPath) : signer.ExportPublicKey();

        var result = manager.Restore(backup, dek, publicKey);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            ok = result.Ok,
            documentCount = result.DocumentCount,
            changeCount = result.ChangeCount,
            safetyCopy = result.SafetyCopyPath,
            error = result.Error
        }, IpcFraming.JsonOptions));

        return result.Ok ? 0 : 1;
    }

    private static int SelfTestCrypto()
    {
        var failures = 0;
        void Check(string name, bool ok)
        {
            Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {name}");
            if (!ok) failures++;
        }

        var key = RandomNumberGenerator.GetBytes(32);
        var plaintext = RandomNumberGenerator.GetBytes(1024 * 1024);

        using var source = new MemoryStream(plaintext);
        using var cipher = new MemoryStream();
        Ideal.Security.AesGcmStreamCipher.Encrypt(source, cipher, key);
        Check("AES-GCM chiffre", cipher.Length > plaintext.Length);

        cipher.Position = 0;
        using var roundTrip = new MemoryStream();
        Ideal.Security.AesGcmStreamCipher.Decrypt(cipher, roundTrip, key);
        Check("AES-GCM déchiffre", roundTrip.ToArray().AsSpan().SequenceEqual(plaintext));

        // Tamper with one ciphertext byte: decryption must fail, not return wrong data.
        cipher.Position = 40;
        var tampered = cipher.ToArray();
        tampered[^20] ^= 0xFF;
        var rejected = false;
        try
        {
            using var s = new MemoryStream(tampered);
            using var o = new MemoryStream();
            Ideal.Security.AesGcmStreamCipher.Decrypt(s, o, key);
        }
        catch (CryptographicException) { rejected = true; }
        Check("AES-GCM rejette l'altération", rejected);

        using var signer = Ideal.Security.Ed25519Signer.Create();
        var data = RandomNumberGenerator.GetBytes(4096);
        var sig = signer.Sign(data);
        Check("Ed25519 vérifie", Ideal.Security.Ed25519Signer.Verify(signer.ExportPublicKey(), data, sig));
        data[0] ^= 0xFF;
        Check("Ed25519 rejette l'altération", !Ideal.Security.Ed25519Signer.Verify(signer.ExportPublicKey(), data, sig));

        var code = Ideal.Security.RecoveryCode.Generate();
        Check("code de récupération", Ideal.Security.RecoveryCode.Normalize(code).Length == 26);

        Console.WriteLine(failures == 0 ? "CRYPTO_SELFTEST_PASS" : $"CRYPTO_SELFTEST_FAIL ({failures})");
        return failures == 0 ? 0 : 1;
    }
}
