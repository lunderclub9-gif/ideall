using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ideal.Security;

public sealed class UpdateManifest
{
    [JsonPropertyOrder(0)] public string Version { get; set; } = "";
    [JsonPropertyOrder(1)] public string ArtifactUrl { get; set; } = "";
    [JsonPropertyOrder(2)] public string Sha256 { get; set; } = "";
    [JsonPropertyOrder(3)] public long SizeBytes { get; set; }
    [JsonPropertyOrder(4)] public long PublishedAtUtc { get; set; }
    [JsonPropertyOrder(5)] public int MinimumSchemaVersion { get; set; }
    [JsonPropertyOrder(6)] public string SignatureBase64 { get; set; } = "";
}

public sealed record UpdateManifestPayload(
    [property:JsonPropertyOrder(0)] string Version,
    [property:JsonPropertyOrder(1)] string ArtifactUrl,
    [property:JsonPropertyOrder(2)] string Sha256,
    [property:JsonPropertyOrder(3)] long SizeBytes,
    [property:JsonPropertyOrder(4)] long PublishedAtUtc,
    [property:JsonPropertyOrder(5)] int MinimumSchemaVersion);

public static class UpdateManifestVerifier
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static byte[] CanonicalPayload(UpdateManifest manifest) =>
        JsonSerializer.SerializeToUtf8Bytes(new UpdateManifestPayload(
            manifest.Version,manifest.ArtifactUrl,manifest.Sha256.ToUpperInvariant(),
            manifest.SizeBytes,manifest.PublishedAtUtc,manifest.MinimumSchemaVersion),Options);

    public static void Sign(UpdateManifest manifest,Ed25519Signer signer) =>
        manifest.SignatureBase64=Convert.ToBase64String(signer.Sign(CanonicalPayload(manifest)));

    public static bool Verify(UpdateManifest manifest,ReadOnlySpan<byte> publicKey,out string? error)
    {
        error=null;
        if(!Version.TryParse(manifest.Version,out _)){error="Invalid update version.";return false;}
        if(!Uri.TryCreate(manifest.ArtifactUrl,UriKind.Absolute,out var uri)||uri.Scheme!="https"||
            uri.Host!="github.com"||!uri.AbsolutePath.StartsWith("/lunderclub9-gif/ideall/releases/download/",StringComparison.Ordinal))
        {error="Update artifact URL is not an approved HTTPS GitHub release asset.";return false;}
        if(manifest.Sha256.Length!=64||!manifest.Sha256.All(Uri.IsHexDigit)){error="Invalid SHA-256.";return false;}
        if(manifest.SizeBytes<=0||manifest.SizeBytes>2L*1024*1024*1024){error="Invalid update artifact size.";return false;}
        if(manifest.MinimumSchemaVersion<0){error="Invalid minimum schema version.";return false;}
        try
        {
            var signature=Convert.FromBase64String(manifest.SignatureBase64);
            if(!Ed25519Signer.Verify(publicKey,CanonicalPayload(manifest),signature)){error="Update signature verification failed.";return false;}
            return true;
        }
        catch(FormatException){error="Update signature encoding is invalid.";return false;}
    }
}
