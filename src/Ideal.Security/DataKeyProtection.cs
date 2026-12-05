using Ideal.Contracts;
using System.Security.Cryptography;
using System.Text;

namespace Ideal.Security;

/// <summary>
/// Protects the data key so the service can start unattended after a reboot
/// (spec v2 §7.2: "Windows DPAPI (service account, machine scope)").
/// </summary>
public interface IDataKeyProtector
{
    /// <summary>Stable slot name written into <c>keyvault.bin</c>.</summary>
    string Name { get; }

    bool IsAvailable { get; }

    byte[] Protect(ReadOnlySpan<byte> data);

    /// <summary>Returns null when the blob does not belong to this machine/account.</summary>
    byte[]? TryUnprotect(ReadOnlySpan<byte> data);
}

/// <summary>
/// DPAPI, machine scope: the blob can only be unwrapped on this Windows machine, by a
/// process running under the service account (or an administrator). A stolen
/// <c>keyvault.bin</c> is useless elsewhere, which is exactly why the portable passphrase
/// and recovery wraps exist alongside it.
/// </summary>
#pragma warning disable CA1416 // Every call is gated by OperatingSystem.IsWindows().
public sealed class DpapiDataKeyProtector : IDataKeyProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("IDEAL-DEK-v1");

    public string Name => "dpapi-machine";

    public bool IsAvailable => OperatingSystem.IsWindows();

    public byte[] Protect(ReadOnlySpan<byte> data)
    {
        if (!IsAvailable)
            throw new PlatformNotSupportedException("DPAPI n'est disponible que sous Windows.");

        return ProtectedData.Protect(data.ToArray(), Entropy, DataProtectionScope.LocalMachine);
    }

    public byte[]? TryUnprotect(ReadOnlySpan<byte> data)
    {
        if (!IsAvailable) return null;

        try
        {
            return ProtectedData.Unprotect(data.ToArray(), Entropy, DataProtectionScope.LocalMachine);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
#pragma warning restore CA1416

/// <summary>
/// CI/Linux stand-in for DPAPI: an AES-256-GCM wrap under a 0600 key file, enabled only
/// when <c>IDEAL_MACHINE_KEY_FILE</c> is set. It proves the keyvault wiring and keeps the
/// verification script runnable off Windows. It is NOT equivalent to DPAPI (the key sits
/// next to the vault) and must never be enabled on a shipped Windows install.
/// </summary>
public sealed class FileMachineKeyProtector(string keyFilePath) : IDataKeyProtector
{
    public string Name => "file-machine-prototype";

    public bool IsAvailable => true;

    public byte[] Protect(ReadOnlySpan<byte> data)
    {
        var key = LoadOrCreateKey() ?? throw new InvalidOperationException(Strings.Cl__machine_illisible_2);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var ciphertext = new byte[data.Length];
        var tag = new byte[16];

        using (var gcm = new AesGcm(key, 16))
            gcm.Encrypt(nonce, data, ciphertext, tag);

        // "IDFM" | nonce(12) | tag(16) | ciphertext
        var result = new byte[4 + 12 + 16 + ciphertext.Length];
        "IDFM"u8.CopyTo(result);
        nonce.CopyTo(result.AsSpan(4));
        tag.CopyTo(result.AsSpan(16));
        ciphertext.CopyTo(result.AsSpan(32));
        return result;
    }

    public byte[]? TryUnprotect(ReadOnlySpan<byte> data)
    {
        if (data.Length < 32 || !data[..4].SequenceEqual("IDFM"u8)) return null;

        var key = LoadKey();
        if (key is null) return null;

        try
        {
            var plaintext = new byte[data.Length - 32];
            using var gcm = new AesGcm(key, 16);
            gcm.Decrypt(data.Slice(4, 12), data.Slice(32), data.Slice(16, 16), plaintext);
            return plaintext;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private byte[]? LoadKey()
    {
        if (!File.Exists(keyFilePath)) return null;
        var key = File.ReadAllBytes(keyFilePath);
        return key.Length == 32 ? key : null;
    }

    private byte[]? LoadOrCreateKey()
    {
        var existing = LoadKey();
        if (existing is not null) return existing;

        var directory = Path.GetDirectoryName(keyFilePath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(keyFilePath, key);
        SecureFile.RestrictPermissions(keyFilePath);
        return key;
    }
}

public static class DataKeyProtectors
{
    /// <summary>
    /// Windows: DPAPI. CI: the file stand-in, only when explicitly enabled. Otherwise null,
    /// which makes first-run setup refuse to complete rather than store the key unprotected.
    /// </summary>
    public static (IDataKeyProtector? Protector, string? Warning) CreateDefault()
    {
        if (OperatingSystem.IsWindows()) return (new DpapiDataKeyProtector(), null);

        var path = Environment.GetEnvironmentVariable("IDEAL_MACHINE_KEY_FILE");
        if (!string.IsNullOrWhiteSpace(path))
            return (new FileMachineKeyProtector(path),
                "PROTOTYPE : protection machine par fichier (Linux/CI uniquement) — " + path);

        return (null, null);
    }
}
