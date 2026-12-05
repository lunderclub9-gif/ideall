using System.Security.Cryptography;
using System.Text;

namespace Ideal.Security;

/// <summary>
/// One-time device pairing code (spec v2 §6.3): 9 characters from a 32-symbol
/// alphabet (~45 bits), 10-minute lifetime, single use, limited attempts, stored
/// only as a salted hash. It is never a key and never a password.
/// </summary>
public sealed class PairingCode
{
    private const string Alphabet = "23456789ABCDEFGHJKMNPQRSTVWXYZ";
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(10);
    public const int MaxAttempts = 5;

    public string Code { get; }
    public DateTimeOffset ExpiresAt { get; }
    public byte[] Salt { get; }
    public byte[] Hash { get; }
    public int Attempts { get; private set; }
    public bool Used { get; private set; }

    private PairingCode(string code, DateTimeOffset expiresAt, byte[] salt, byte[] hash)
    {
        Code = code;
        ExpiresAt = expiresAt;
        Salt = salt;
        Hash = hash;
    }

    public static PairingCode Generate(TimeSpan? lifetime = null)
    {
        var chars = new char[9];
        for (var i = 0; i < chars.Length; i++)
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];

        var code = string.Join(' ', new[] { new string(chars, 0, 3), new string(chars, 3, 3), new string(chars, 6, 3) });
        var salt = RandomNumberGenerator.GetBytes(16);
        var normalized = Normalize(code);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized + Convert.ToHexString(salt)));

        return new PairingCode(code, DateTimeOffset.UtcNow.Add(lifetime ?? DefaultLifetime), salt, hash);
    }

    public static string Normalize(string code) =>
        new string(code.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    public PairingResult TryClaim(string candidate)
    {
        if (Used) return PairingResult.Reused;
        if (DateTimeOffset.UtcNow > ExpiresAt) return PairingResult.Expired;
        if (Attempts >= MaxAttempts) return PairingResult.LockedOut;

        Attempts++;

        var normalized = Normalize(candidate);
        var expected = Hash;
        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(normalized + Convert.ToHexString(Salt)));

        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
            return Attempts >= MaxAttempts ? PairingResult.LockedOut : PairingResult.Invalid;

        Used = true;
        return PairingResult.Accepted;
    }
}

public enum PairingResult { Accepted, Invalid, Expired, Reused, LockedOut }
