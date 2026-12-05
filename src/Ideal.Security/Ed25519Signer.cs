using System.Security.Cryptography;
using NSec.Cryptography;

namespace Ideal.Security;

/// <summary>
/// Ed25519 signatures for update manifests and backups — the free substitute for a
/// paid Authenticode certificate (decision D-06). The public key is compiled into the
/// applications, so a tampered artifact cannot be installed even though the installer
/// itself is not code-signed.
/// </summary>
public sealed class Ed25519Signer : IDisposable
{
    private static readonly SignatureAlgorithm Algorithm = SignatureAlgorithm.Ed25519;
    private readonly Key _key;

    private Ed25519Signer(Key key) => _key = key;

    public static Ed25519Signer Create()
    {
        return new Ed25519Signer(Key.Create(Algorithm, new KeyCreationParameters
        {
            ExportPolicy = KeyExportPolicies.AllowPlaintextExport
        }));
    }

    public static Ed25519Signer FromSeed(ReadOnlySpan<byte> seed)
        => new(Key.Import(Algorithm, seed, KeyBlobFormat.RawPrivateKey));

    public byte[] ExportSeed() => _key.Export(KeyBlobFormat.RawPrivateKey);
    public byte[] ExportPublicKey() => _key.PublicKey.Export(KeyBlobFormat.RawPublicKey);

    public byte[] Sign(ReadOnlySpan<byte> data) => Algorithm.Sign(_key, data);

    public static bool Verify(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        try
        {
            return Algorithm.Verify(PublicKey.Import(Algorithm, publicKey, KeyBlobFormat.RawPublicKey), data, signature);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    public void Dispose() => _key.Dispose();
}
