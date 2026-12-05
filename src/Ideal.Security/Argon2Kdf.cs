using System.Security.Cryptography;
using Konscious.Security.Cryptography;

namespace Ideal.Security;

/// <summary>
/// Argon2id KDF used to derive a Key-Encryption-Key from the owner passphrase and
/// from the recovery code (spec v2 §7.2). Parameters follow the audit recommendation:
/// 64 MiB, 3 iterations, 4 lanes — ~1 s on a low-end PC, which is acceptable for a
/// once-per-session unlock and hostile to offline guessing.
/// </summary>
public static class Argon2Kdf
{
    public const int MemoryKb = 64 * 1024;
    public const int Iterations = 3;
    public const int Parallelism = 4;
    public const int SaltBytes = 16;
    public const int KeyBytes = 32;

    public static byte[] NewSalt() => RandomNumberGenerator.GetBytes(SaltBytes);

    public static byte[] Derive(string secret, byte[] salt,
        int memoryKb = MemoryKb, int iterations = Iterations, int parallelism = Parallelism)
    {
        if (string.IsNullOrEmpty(secret)) throw new ArgumentException("Secret must not be empty.", nameof(secret));
        if (salt.Length < SaltBytes) throw new ArgumentException("Salt is too short.", nameof(salt));

        using var argon2 = new Argon2id(System.Text.Encoding.UTF8.GetBytes(secret))
        {
            Salt = salt,
            MemorySize = memoryKb,
            Iterations = iterations,
            DegreeOfParallelism = parallelism
        };

        return argon2.GetBytes(KeyBytes);
    }
}
