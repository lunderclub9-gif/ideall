using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Ideal.Security;

/// <summary>
/// Chunked AES-256-GCM so a multi-gigabyte backup or attachment never has to fit in
/// memory (mandatory on a 4 GB machine — spec v2 §3.3, §16.1).
///
    /// Format: header (magic "IDL2" | chunkSize:int32 | noncePrefix:8) followed by
    /// chunks of [length:int32][ciphertext][tag:16], then an authenticated zero-length
    /// final frame [length:0][tag:16].
    /// IDL1 remains readable for existing backups and blobs.
/// noncePrefix || counter:int32, and the chunk index is bound as associated data so
/// chunks cannot be reordered or dropped silently.
/// </summary>
public static class AesGcmStreamCipher
{
    private static readonly byte[] MagicV1 = "IDL1"u8.ToArray();
    private static readonly byte[] MagicV2 = "IDL2"u8.ToArray();
    public const int DefaultChunkSize = 64 * 1024;
    private const int TagSize = 16;
    private const int NoncePrefixSize = 8;

    public static void Encrypt(Stream input, Stream output, ReadOnlySpan<byte> key, int chunkSize = DefaultChunkSize)
    {
        if (key.Length != 32) throw new ArgumentException("Key must be 32 bytes.", nameof(key));
        if (chunkSize < 1024 || chunkSize > 16 * 1024 * 1024) throw new ArgumentOutOfRangeException(nameof(chunkSize));

        var noncePrefix = RandomNumberGenerator.GetBytes(NoncePrefixSize);
        output.Write(MagicV2);
        Span<byte> header = stackalloc byte[4 + NoncePrefixSize];
        BinaryPrimitives.WriteInt32LittleEndian(header[..4], chunkSize);
        noncePrefix.CopyTo(header[4..]);
        output.Write(header);

        using var gcm = new AesGcm(key, TagSize);
        var buffer = new byte[chunkSize];
        var sealed_ = new byte[chunkSize];
        var tag = new byte[TagSize];
        var nonce = new byte[12];
        noncePrefix.CopyTo(nonce, 0);

        var counter = 0;
        Span<byte> len = stackalloc byte[4];
        int read;
        while ((read = ReadAtLeastOne(input, buffer)) > 0)
        {
            BinaryPrimitives.WriteInt32LittleEndian(nonce.AsSpan(NoncePrefixSize), counter);
            var aad = Aad(counter);

            var plain = buffer.AsSpan(0, read);
            var cipher = sealed_.AsSpan(0, read);
            gcm.Encrypt(nonce, plain, cipher, tag, aad);

            BinaryPrimitives.WriteInt32LittleEndian(len, read);
            output.Write(len);
            output.Write(cipher);
            output.Write(tag);
            if (counter == int.MaxValue) throw new CryptographicException("Encrypted stream frame counter overflow.");
            counter++;
        }

        // Authenticate the final frame with a fresh nonce/counter and distinct AAD.
        BinaryPrimitives.WriteInt32LittleEndian(len, 0);
        output.Write(len);
        BinaryPrimitives.WriteInt32LittleEndian(nonce.AsSpan(NoncePrefixSize), counter);
        gcm.Encrypt(nonce, ReadOnlySpan<byte>.Empty, Span<byte>.Empty, tag, Aad(counter, finalMarker: true));
        output.Write(tag);

        CryptographicOperations.ZeroMemory(buffer);
        CryptographicOperations.ZeroMemory(sealed_);
    }

    public static void Decrypt(Stream input, Stream output, ReadOnlySpan<byte> key)
    {
        if (key.Length != 32) throw new ArgumentException("Key must be 32 bytes.", nameof(key));

        Span<byte> magic = stackalloc byte[4];
        ReadExact(input, magic);
        var v2 = magic.SequenceEqual(MagicV2);
        if (!v2 && !magic.SequenceEqual(MagicV1)) throw new CryptographicException("Not an IDEAL encrypted stream.");

        Span<byte> header = stackalloc byte[4 + NoncePrefixSize];
        ReadExact(input, header);
        var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(header[..4]);
        if (chunkSize < 1024 || chunkSize > 16 * 1024 * 1024)
            throw new CryptographicException("Invalid chunk size.");

        var noncePrefix = header[4..].ToArray();
        using var gcm = new AesGcm(key, TagSize);
        var cipher = new byte[chunkSize];
        var plain = new byte[chunkSize];
        var tag = new byte[TagSize];
        var nonce = new byte[12];
        noncePrefix.CopyTo(nonce, 0);

        var counter = 0;
        var sawFinalMarker = false;
        Span<byte> len = stackalloc byte[4];
        while (true)
        {
            var got = ReadUpTo(input, len);
            if (got == 0) break;
            if (got != 4) throw new CryptographicException("Truncated frame.");

            var length = BinaryPrimitives.ReadInt32LittleEndian(len);
            if (length == 0 && v2)
            {
                ReadExact(input, tag);
                BinaryPrimitives.WriteInt32LittleEndian(nonce.AsSpan(NoncePrefixSize), counter);
                try
                {
                    gcm.Decrypt(nonce, ReadOnlySpan<byte>.Empty, tag, Span<byte>.Empty, Aad(counter, finalMarker: true));
                }
                catch (CryptographicException)
                {
                    throw new CryptographicException("Invalid encrypted stream final frame.");
                }
                sawFinalMarker = true;
                break;
            }
            if (length <= 0 || length > chunkSize) throw new CryptographicException("Invalid frame length.");

            ReadExact(input, cipher.AsSpan(0, length));
            ReadExact(input, tag);

            BinaryPrimitives.WriteInt32LittleEndian(nonce.AsSpan(NoncePrefixSize), counter);
            gcm.Decrypt(nonce, cipher.AsSpan(0, length), tag, plain.AsSpan(0, length), Aad(counter));
            output.Write(plain, 0, length);
            if (counter == int.MaxValue) throw new CryptographicException("Encrypted stream frame counter overflow.");
            counter++;
        }

        CryptographicOperations.ZeroMemory(cipher);
        CryptographicOperations.ZeroMemory(plain);
        if (v2 && !sawFinalMarker) throw new CryptographicException("Truncated encrypted stream: final marker missing.");
        if (v2 && input.ReadByte() != -1) throw new CryptographicException("Trailing bytes after encrypted stream final frame.");
    }

    private static byte[] Aad(int counter, bool finalMarker = false)
    {
        var aad = new byte[finalMarker ? 5 : 4];
        BinaryPrimitives.WriteInt32LittleEndian(aad, counter);
        if (finalMarker) aad[4] = 0xFF;
        return aad;
    }

    private static int ReadAtLeastOne(Stream s, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = s.Read(buffer, total, buffer.Length - total);
            if (n == 0) break;
            total += n;
        }
        return total;
    }

    private static int ReadUpTo(Stream s, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = s.Read(buffer[total..]);
            if (n == 0) break;
            total += n;
        }
        return total;
    }

    private static void ReadExact(Stream s, Span<byte> buffer)
    {
        if (ReadUpTo(s, buffer) != buffer.Length) throw new CryptographicException("Truncated stream.");
    }
}
