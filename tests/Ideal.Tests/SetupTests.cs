using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ideal.Contracts;
using Ideal.Ipc;
using Ideal.Security;
using Ideal.Server;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ideal.Tests;

public sealed class SetupTests : IDisposable
{
    private const string GoodPassphrase = "cheval-orage-42-tulipe";
    private readonly string _root;
    private readonly ServerOptions _options;
    private readonly TestProtector _protector = new();

    public SetupTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ideal-setup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _options = new ServerOptions { DataDirectory = _root };
        Environment.SetEnvironmentVariable("IDEAL_DATA_DIR", _root);
    }

    private SetupService CreateService(IDataKeyProtector? protector = null) =>
        new(ServerPaths.Create(_options), protector ?? _protector, NullLogger<SetupService>.Instance);

    private SetupService CreateServiceWithoutProtector() =>
        new(ServerPaths.Create(_options), null, NullLogger<SetupService>.Instance);

    // ---------- keyvault ----------

    [Fact]
    public void Vault_roundtrips_passphrase_recovery_and_machine_slots()
    {
        var dek = RandomNumberGenerator.GetBytes(32);
        var vault = KeyVaultFile.Create(dek, GoodPassphrase, "ABCD-EFGH-JKLM-NPQR-STUV-WXYZ", _protector);
        var path = Path.Combine(_root, "keys", "keyvault.bin");
        vault.Save(path);

        var loaded = KeyVaultFile.Load(path);

        Assert.Equal(dek, loaded.UnlockWithPassphrase(GoodPassphrase));
        Assert.Equal(dek, loaded.UnlockWithMachine(_protector));
        // Typed back with spaces and lower case: separators and case must not matter.
        Assert.Equal(dek, loaded.UnlockWithRecovery("abcd efgh jklm npqr stuv wxyz"));
        Assert.Null(loaded.UnlockWithPassphrase("mauvaise-phrase-de-passe"));
        Assert.Null(loaded.UnlockWithMachine(new UnrelatedProtector()));
        Assert.True(loaded.HasSlot(KeySlotKind.Machine));
    }

    [Fact]
    public void Vault_reads_the_phase0_two_wrap_format()
    {
        var dek = RandomNumberGenerator.GetBytes(32);
        var passWrap = WrappedKey.Wrap(dek, "phrase-phase0");
        var recWrap = WrappedKey.Wrap(dek, "CODE-PHASE0-BRUT");

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
        {
            var pass = passWrap.ToBytes();
            var rec = recWrap.ToBytes();
            writer.Write(pass.Length);
            writer.Write(pass);
            writer.Write(rec.Length);
            writer.Write(rec);
        }

        var vault = KeyVaultFile.Parse(stream.ToArray());

        Assert.Equal(dek, vault.UnlockWithPassphrase("phrase-phase0"));
        // Phase 0 wrapped the code verbatim, dashes included.
        Assert.Equal(dek, vault.UnlockWithRecovery("CODE-PHASE0-BRUT"));
        Assert.False(vault.HasSlot(KeySlotKind.Machine));
    }

    [Fact]
    public void Vault_rejects_a_tampered_slot()
    {
        var dek = RandomNumberGenerator.GetBytes(32);
        var vault = KeyVaultFile.Create(dek, GoodPassphrase, "ABCD-EFGH-JKLM-NPQR-STUV-WXYZ", _protector);
        var path = Path.Combine(_root, "kv-tampered.bin");
        vault.Save(path);

        var bytes = File.ReadAllBytes(path);
        bytes[^1] ^= 0xFF;
        File.WriteAllBytes(path, bytes);

        var loaded = KeyVaultFile.Load(path);

        // Only the machine slot was damaged. Losing DPAPI availability must not cost the
        // owner access: the portable passphrase wrap is an independent slot.
        Assert.Null(loaded.UnlockWithMachine(_protector));
        Assert.Equal(dek, loaded.UnlockWithPassphrase(GoodPassphrase));
        Assert.Equal(dek, loaded.UnlockWithRecovery("ABCD-EFGH-JKLM-NPQR-STUV-WXYZ"));
    }

    // ---------- first-run setup ----------

    [Fact]
    public void Setup_refuses_a_weak_passphrase()
    {
        using var service = CreateService();

        Assert.Null(service.Begin("court", "court", out var tooShort));
        Assert.Contains("12", tooShort);

        Assert.Null(service.Begin(GoodPassphrase, "autre-chose-entierement", out var mismatch));
        Assert.Contains("correspondent", mismatch);

        Assert.Null(service.Begin("motdepasse123", "motdepasse123", out var common));
        Assert.Contains("courante", common);

        Assert.Equal("unprovisioned", service.Status().State);
    }

    [Fact]
    public void Setup_requires_machine_protection()
    {
        using var service = CreateServiceWithoutProtector();

        Assert.Null(service.Begin(GoodPassphrase, GoodPassphrase, out var error));
        Assert.Contains("DPAPI", error);
        Assert.False(service.IsProvisioned);
    }

    [Fact]
    public void Setup_writes_the_vault_only_after_the_recovery_code_is_confirmed()
    {
        using var service = CreateService();
        Assert.Equal("unprovisioned", service.Status().State);

        var begin = service.Begin(GoodPassphrase, GoodPassphrase, out var error);
        Assert.NotNull(begin);
        Assert.Null(error);
        Assert.Equal("pending", service.Status().State);
        Assert.False(service.IsProvisioned);        // nothing on disk yet

        Assert.False(service.Confirm(begin!.SetupId, "MAUVAIS-CODE", out var wrong));
        Assert.Contains("incorrect", wrong);
        Assert.False(service.IsProvisioned);

        Assert.True(service.Confirm(begin.SetupId, begin.RecoveryCode, out error));
        Assert.Null(error);
        Assert.True(service.IsProvisioned);
        Assert.Equal("ready", service.Status().State);

        var vault = KeyVaultFile.Load(Path.Combine(_root, "keys", "keyvault.bin"));
        Assert.Equal(32, vault.UnlockWithPassphrase(GoodPassphrase)!.Length);
        Assert.Equal(32, vault.UnlockWithMachine(_protector)!.Length);
        Assert.Null(vault.UnlockWithPassphrase("mauvaise-phrase-de-passe"));

        Assert.True(File.Exists(Path.Combine(_root, "keys", "update-signing.pub")));
    }

    [Fact]
    public void Setup_cannot_run_twice()
    {
        using var service = CreateService();
        var begin = service.Begin(GoodPassphrase, GoodPassphrase, out _)!;
        Assert.True(service.Confirm(begin.SetupId, begin.RecoveryCode, out _));

        Assert.Null(service.Begin(GoodPassphrase, GoodPassphrase, out var error));
        Assert.Contains("déjà configuré", error);
    }

    [Fact]
    public void Setup_cancels_after_too_many_wrong_codes()
    {
        using var service = CreateService();
        var begin = service.Begin(GoodPassphrase, GoodPassphrase, out _)!;

        for (var i = 0; i < 5; i++)
            Assert.False(service.Confirm(begin.SetupId, "FAUX-CODE", out _));

        // Pending state discarded: even the right code no longer works, nothing was written.
        Assert.False(service.Confirm(begin.SetupId, begin.RecoveryCode, out _));
        Assert.False(service.IsProvisioned);
        Assert.Equal("unprovisioned", service.Status().State);
    }

    [Fact]
    public void Setup_adopts_and_removes_the_phase0_plaintext_key()
    {
        var legacyKey = RandomNumberGenerator.GetBytes(32);
        Directory.CreateDirectory(Path.Combine(_root, "keys"));
        var legacyPath = Path.Combine(_root, "keys", "dek.bin");
        File.WriteAllBytes(legacyPath, legacyKey);

        using var service = CreateService();
        var begin = service.Begin(GoodPassphrase, GoodPassphrase, out var error)!;

        Assert.Null(error);
        Assert.True(begin.AdoptsLegacyKey);
        Assert.True(File.Exists(legacyPath));       // kept until the wrap is safely written

        Assert.True(service.Confirm(begin.SetupId, begin.RecoveryCode, out _));

        Assert.False(File.Exists(legacyPath));      // no plaintext key left behind
        var vault = KeyVaultFile.Load(Path.Combine(_root, "keys", "keyvault.bin"));
        Assert.Equal(legacyKey, vault.UnlockWithPassphrase(GoodPassphrase));
    }

    [Fact]
    public async Task Setup_mode_ipc_serves_setup_and_refuses_data_methods()
    {
        var paths = ServerPaths.Create(_options);
        var token = paths.EnsureIpcToken();
        using var setup = CreateService();
        using var cts = new CancellationTokenSource();

        var state = new ServerState
        {
            ServerId = paths.ServerId,
            DataDirectory = _root,
            SetupState = "unprovisioned",
            DatabaseState = "en attente de configuration"
        };

        var server = new IpcServer(state, null, () => Encoding.UTF8.GetBytes(token),
            _ => Task.FromResult<object?>(null), NullLogger<IpcServer>.Instance, setup);
        var serverTask = server.RunAsync(cts.Token);

        try
        {
            using var client = new IpcClient();
            await client.ConnectAsync(4000);

            var status = await client.CallAsync<SetupStatusDto>("setup.status");
            Assert.NotNull(status);
            Assert.Equal("unprovisioned", status!.State);

            var refused = await client.CallAsync("document.list");
            Assert.False(refused.Ok);
            Assert.Equal(ErrorCodes.SetupRequired, refused.Code);

            var begin = await client.CallAsync("setup.begin", new JsonObject
            {
                ["passphrase"] = GoodPassphrase,
                ["confirmation"] = GoodPassphrase
            });
            Assert.True(begin.Ok);

            var result = begin.Result!.Deserialize<SetupBeginResultDto>(IpcFraming.JsonOptions)!;
            var confirm = await client.CallAsync("setup.confirm", new JsonObject
            {
                ["setupId"] = result.SetupId,
                ["code"] = result.RecoveryCode
            });

            Assert.True(confirm.Ok);
            Assert.True(setup.IsProvisioned);
        }
        finally
        {
            cts.Cancel();
            try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch (Exception) { }
        }
    }

    // ---------- helpers ----------

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("IDEAL_DATA_DIR", null);
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    /// <summary>Stands in for DPAPI: the vault wiring is identical, the protector is not.</summary>
    private sealed class TestProtector : IDataKeyProtector
    {
        private static readonly byte[] Key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();

        public string Name => "test-machine";
        public bool IsAvailable => true;

        public byte[] Protect(ReadOnlySpan<byte> data)
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var ciphertext = new byte[data.Length];
            var tag = new byte[16];
            using (var gcm = new AesGcm(Key, 16)) gcm.Encrypt(nonce, data, ciphertext, tag);

            var result = new byte[4 + 12 + 16 + ciphertext.Length];
            "TEST"u8.CopyTo(result);
            nonce.CopyTo(result.AsSpan(4));
            tag.CopyTo(result.AsSpan(16));
            ciphertext.CopyTo(result.AsSpan(32));
            return result;
        }

        public byte[]? TryUnprotect(ReadOnlySpan<byte> data)
        {
            if (data.Length < 32 || !data[..4].SequenceEqual("TEST"u8)) return null;
            try
            {
                var plaintext = new byte[data.Length - 32];
                using var gcm = new AesGcm(Key, 16);
                gcm.Decrypt(data.Slice(4, 12), data.Slice(32), data.Slice(16, 16), plaintext);
                return plaintext;
            }
            catch (CryptographicException)
            {
                return null;
            }
        }
    }

    private sealed class UnrelatedProtector : IDataKeyProtector
    {
        public string Name => "autre-machine";
        public bool IsAvailable => true;
        public byte[] Protect(ReadOnlySpan<byte> data) => data.ToArray();
        public byte[]? TryUnprotect(ReadOnlySpan<byte> data) => null;
    }
}
