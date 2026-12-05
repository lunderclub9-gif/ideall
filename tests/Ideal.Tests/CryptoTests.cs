using System.Security.Cryptography;
using Ideal.Security;
using Xunit;

namespace Ideal.Tests;

public sealed class CryptoTests
{
    // Argon2 with production parameters is ~1 s per derivation; tests keep them lower
    // but verify that stored parameters are honoured on unwrap.
    private const int TestMemoryKb = 1024;
    private const int TestIterations = 2;
    private const int TestParallelism = 1;

    [Fact]
    public void Dek_wrap_and_unwrap_with_passphrase()
    {
        var dek = RandomNumberGenerator.GetBytes(32);
        var wrapped = WrappedKey.Wrap(dek, "phrase secrète", TestMemoryKb, TestIterations, TestParallelism);

        var roundTripped = WrappedKey.FromBytes(wrapped.ToBytes());
        var unwrapped = roundTripped.TryUnwrap("phrase secrète");

        Assert.NotNull(unwrapped);
        Assert.Equal(dek, unwrapped);
    }

    [Fact]
    public void Wrong_passphrase_returns_null_never_garbage()
    {
        var wrapped = WrappedKey.Wrap(RandomNumberGenerator.GetBytes(32), "bonne phrase",
            TestMemoryKb, TestIterations, TestParallelism);

        Assert.Null(wrapped.TryUnwrap("mauvaise phrase"));
    }

    [Fact]
    public void Recovery_code_unlocks_when_passphrase_is_lost()
    {
        var vault = KeyVault.CreateNew("phrase d'origine");
        var storedRecovery = vault.RecoveryWrap.ToBytes();
        var storedPass = vault.PassphraseWrap.ToBytes();

        var unlockedWithRecovery = KeyVault.Unlock(
            WrappedKey.FromBytes(storedPass), WrappedKey.FromBytes(storedRecovery), vault.RecoveryCode);

        Assert.NotNull(unlockedWithRecovery);
        Assert.Equal(vault.Dek, unlockedWithRecovery);
    }

    [Fact]
    public void Recovery_code_is_normalised_and_sized()
    {
        var code = RecoveryCode.Generate();
        Assert.Equal(26, RecoveryCode.Normalize(code).Length);
        Assert.Contains('-', code);
    }

    [Fact]
    public void AesGcm_stream_round_trips_large_payload_without_buffering()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var payload = RandomNumberGenerator.GetBytes(5 * 1024 * 1024);

        using var input = new MemoryStream(payload);
        using var cipher = new MemoryStream();
        AesGcmStreamCipher.Encrypt(input, cipher, key);

        cipher.Position = 0;
        using var output = new MemoryStream();
        AesGcmStreamCipher.Decrypt(cipher, output, key);

        Assert.Equal(payload.Length, output.Length);
        Assert.Equal(SHA256.HashData(payload), SHA256.HashData(output.ToArray()));
    }

    [Fact]
    public void AesGcm_rejects_tampered_ciphertext()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        using var input = new MemoryStream(RandomNumberGenerator.GetBytes(200_000));
        using var cipher = new MemoryStream();
        AesGcmStreamCipher.Encrypt(input, cipher, key);

        var tampered = cipher.ToArray();
        tampered[^25] ^= 0xFF;

        using var s = new MemoryStream(tampered);
        using var o = new MemoryStream();
        Assert.ThrowsAny<CryptographicException>(() => AesGcmStreamCipher.Decrypt(s, o, key));
    }

    [Fact]
    public void AesGcm_rejects_missing_final_marker()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        using var input = new MemoryStream(RandomNumberGenerator.GetBytes(64 * 1024));
        using var cipher = new MemoryStream();
        AesGcmStreamCipher.Encrypt(input, cipher, key);

        var truncated = cipher.ToArray()[..^4];
        using var s = new MemoryStream(truncated);
        using var o = new MemoryStream();
        Assert.ThrowsAny<CryptographicException>(() => AesGcmStreamCipher.Decrypt(s, o, key));
    }

    [Fact]
    public void AesGcm_rejects_forged_final_frame_and_trailing_bytes()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        using var input = new MemoryStream(RandomNumberGenerator.GetBytes(128_000));
        using var cipher = new MemoryStream();
        AesGcmStreamCipher.Encrypt(input, cipher, key);

        var forged = cipher.ToArray();
        forged[^1] ^= 0x01;
        Assert.ThrowsAny<CryptographicException>(() => AesGcmStreamCipher.Decrypt(new MemoryStream(forged), new MemoryStream(), key));

        var trailing = cipher.ToArray().Concat(new byte[] { 0x42 }).ToArray();
        Assert.ThrowsAny<CryptographicException>(() => AesGcmStreamCipher.Decrypt(new MemoryStream(trailing), new MemoryStream(), key));
    }

    [Fact]
    public void Signed_update_manifest_rejects_tampered_release_metadata()
    {
        using var signer=Ed25519Signer.Create();
        var manifest=new UpdateManifest
        {
            Version="0.2.0",
            ArtifactUrl="https://github.com/lunderclub9-gif/ideall/releases/download/v0.2.0/IDEAL-0.2.0.msi",
            Sha256=new string('A',64),
            SizeBytes=123456,
            PublishedAtUtc=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            MinimumSchemaVersion=13
        };
        UpdateManifestVerifier.Sign(manifest,signer);
        Assert.True(UpdateManifestVerifier.Verify(manifest,signer.ExportPublicKey(),out _));
        manifest.SizeBytes++;
        Assert.False(UpdateManifestVerifier.Verify(manifest,signer.ExportPublicKey(),out _));
    }

    [Fact]
    public void Ed25519_signature_detects_tampering()
    {
        using var signer = Ed25519Signer.Create();
        var payload = RandomNumberGenerator.GetBytes(2048);
        var signature = signer.Sign(payload);

        Assert.True(Ed25519Signer.Verify(signer.ExportPublicKey(), payload, signature));

        payload[10] ^= 0x01;
        Assert.False(Ed25519Signer.Verify(signer.ExportPublicKey(), payload, signature));
    }
}
