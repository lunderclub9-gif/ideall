using System.Security.Cryptography;
using System.Text;

namespace Ideal.Security;

/// <summary>A 32-byte data key wrapped by a KEK derived from a human secret.</summary>
public sealed record WrappedKey(byte[] Salt, byte[] Nonce, byte[] Ciphertext, byte[] Tag, int MemoryKb, int Iterations, int Parallelism)
{
    public static WrappedKey Wrap(ReadOnlySpan<byte> dek, string secret, int memoryKb = Argon2Kdf.MemoryKb,
        int iterations = Argon2Kdf.Iterations, int parallelism = Argon2Kdf.Parallelism)
    {
        var salt = Argon2Kdf.NewSalt();
        var kek = Argon2Kdf.Derive(secret, salt, memoryKb, iterations, parallelism);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var ct = new byte[dek.Length];
            var tag = new byte[16];
            using var gcm = new AesGcm(kek, 16);
            gcm.Encrypt(nonce, dek, ct, tag);
            return new WrappedKey(salt, nonce, ct, tag, memoryKb, iterations, parallelism);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    /// <summary>Returns null when the secret is wrong (GCM authentication failure).</summary>
    public byte[]? TryUnwrap(string secret)
    {
        var kek = Argon2Kdf.Derive(secret, Salt, MemoryKb, Iterations, Parallelism);
        try
        {
            var dek = new byte[Ciphertext.Length];
            using var gcm = new AesGcm(kek, 16);
            gcm.Decrypt(Nonce, Ciphertext, Tag, dek);
            return dek;
        }
        catch (CryptographicException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    public byte[] ToBytes()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("IDKW1"u8.ToArray());
        w.Write(MemoryKb); w.Write(Iterations); w.Write(Parallelism);
        w.Write(Salt.Length); w.Write(Salt);
        w.Write(Nonce.Length); w.Write(Nonce);
        w.Write(Ciphertext.Length); w.Write(Ciphertext);
        w.Write(Tag.Length); w.Write(Tag);
        w.Flush();
        return ms.ToArray();
    }

    public static WrappedKey FromBytes(byte[] data)
    {
        using var ms = new MemoryStream(data, writable: false);
        using var r = new BinaryReader(ms);
        var magic = r.ReadBytes(5);
        if (magic.Length != 5 || !magic.AsSpan().SequenceEqual("IDKW1"u8))
            throw new CryptographicException("Bad wrapped key.");

        var memory = r.ReadInt32();
        var iterations = r.ReadInt32();
        var parallelism = r.ReadInt32();
        var salt = r.ReadBytes(r.ReadInt32());
        var nonce = r.ReadBytes(r.ReadInt32());
        var ct = r.ReadBytes(r.ReadInt32());
        var tag = r.ReadBytes(r.ReadInt32());
        return new WrappedKey(salt, nonce, ct, tag, memory, iterations, parallelism);
    }
}

/// <summary>
/// The three-wrap key hierarchy from spec v2 §7.2:
///   DEK  ├─ wrapped by Argon2id(owner passphrase)   → primary, works on any PC
///        └─ wrapped by Argon2id(recovery code)      → last resort, printed once
/// DPAPI wrapping for unattended daily backups is added in Phase 1 (Windows-only path);
/// Phase 0 proves the portable wraps, which are the ones a replacement PC depends on.
/// </summary>
public sealed class KeyVault
{
    public byte[] Dek { get; }
    public WrappedKey PassphraseWrap { get; private set; }
    public WrappedKey RecoveryWrap { get; private set; }
    public string RecoveryCode { get; }

    private KeyVault(byte[] dek, WrappedKey pass, WrappedKey recovery, string code)
    {
        Dek = dek; PassphraseWrap = pass; RecoveryWrap = recovery; RecoveryCode = code;
    }

    public static KeyVault CreateNew(string ownerPassphrase)
    {
        var dek = RandomNumberGenerator.GetBytes(32);
        var code = Ideal.Security.RecoveryCode.Generate();
        return new KeyVault(dek, WrappedKey.Wrap(dek, ownerPassphrase), WrappedKey.Wrap(dek, code), code);
    }

    /// <summary>
    /// Wraps an EXISTING data key. First-run setup must use this overload: creating a
    /// fresh random DEK here would wrap a key that decrypts nothing, and backups would
    /// become unrestorable — the exact failure a key hierarchy exists to prevent.
    /// </summary>
    public static KeyVault WrapExisting(byte[] dek, string ownerPassphrase)
    {
        if (dek.Length != 32) throw new ArgumentException("The data key must be 32 bytes.", nameof(dek));
        var code = Ideal.Security.RecoveryCode.Generate();
        return new KeyVault(dek, WrappedKey.Wrap(dek, ownerPassphrase), WrappedKey.Wrap(dek, code), code);
    }

    public void ChangePassphrase(string newPassphrase) => PassphraseWrap = WrappedKey.Wrap(Dek, newPassphrase);

    /// <summary>Unlocks with a passphrase, falling back to the recovery code.</summary>
    public static byte[]? Unlock(WrappedKey passWrap, WrappedKey recoveryWrap, string secret)
    {
        return passWrap.TryUnwrap(secret) ?? recoveryWrap.TryUnwrap(secret);
    }

    public void Zeroize() => CryptographicOperations.ZeroMemory(Dek);
}

/// <summary>
/// 128-bit recovery code rendered as 26 Crockford base32 characters in 6 groups.
/// Ambiguous characters (0/O, 1/I/L) are excluded so it can be read off paper.
/// </summary>
public static class RecoveryCode
{
    // Exactly 32 symbols (Crockford-style, minus I and O) so a 5-bit index is always valid.
    private const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    public static string Generate()
    {
        var bytes = RandomNumberGenerator.GetBytes(16);
        var sb = new StringBuilder(32);
        var bits = 0;
        var acc = 0;
        foreach (var b in bytes)
        {
            acc = (acc << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                sb.Append(Alphabet[((acc >> bits) & 0x1F) % Alphabet.Length]);
            }
        }
        if (bits > 0) sb.Append(Alphabet[((acc << (5 - bits)) & 0x1F) % Alphabet.Length]);

        var raw = sb.ToString();
        var groups = new List<string>();
        for (var i = 0; i < raw.Length; i += 4)
            groups.Add(raw.Substring(i, Math.Min(4, raw.Length - i)));
        return string.Join('-', groups);
    }

    public static string Normalize(string code) =>
        new string(code.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
}
