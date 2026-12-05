using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Ideal.Security;

/// <summary>
/// A local, zero-cost PKI: one P-384 CA generated at install, a server certificate
/// and per-device client certificates issued at pairing (spec v2 §6.6, §7.1).
/// No public CA, no ACME, no cost.
/// </summary>
public sealed class LocalPki
{
    public X509Certificate2 Ca { get; }
    public X509Certificate2 Server { get; }

    private LocalPki(X509Certificate2 ca, X509Certificate2 server)
    {
        Ca = ca;
        Server = server;
    }

    public static LocalPki Create(string serverId, IEnumerable<string>? extraDnsNames = null)
    {
        using var caKey = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var caReq = new CertificateRequest($"CN=IDEAL Local CA {serverId}", caKey, HashAlgorithmName.SHA384);
        caReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        caReq.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        caReq.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(caReq.PublicKey, false));

        var ca = caReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));

        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddDnsName($"ideal-{serverId}.local");
        san.AddDnsName(Environment.MachineName);
        san.AddIpAddress(IPAddress.Loopback);
        san.AddIpAddress(IPAddress.IPv6Loopback);
        foreach (var dns in extraDnsNames ?? Array.Empty<string>())
        {
            if (!string.IsNullOrWhiteSpace(dns)) san.AddDnsName(dns);
        }

        var server = IssueLeaf(ca, caKey, $"CN=IDEAL-{serverId}", san,
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            new OidCollection { new("1.3.6.1.5.5.7.3.1") });

        return new LocalPki(ca, server);
    }

    /// <summary>Issues a device (client) certificate for mTLS.</summary>
    public X509Certificate2 IssueDeviceCertificate(string deviceId, string deviceName)
    {
        using var caKey = Ca.GetECDsaPrivateKey() ?? throw new InvalidOperationException("CA private key unavailable.");
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName($"device-{deviceId}");

        return IssueLeaf(Ca, caKey, $"CN={deviceName} [{deviceId}]", san,
            X509KeyUsageFlags.DigitalSignature,
            new OidCollection { new("1.3.6.1.5.5.7.3.2") });
    }

    private static X509Certificate2 IssueLeaf(X509Certificate2 issuer, ECDsa issuerKey, string subject,
        SubjectAlternativeNameBuilder san, X509KeyUsageFlags usage, OidCollection ekus)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest(subject, key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(usage, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(ekus, false));
        req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));

        var serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F;

        using var publicOnly = req.Create(issuer, DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddYears(5), serial);
        return publicOnly.CopyWithPrivateKey(key);
    }

    public void Save(string directory, string? password = null)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, "ca.pfx"), Ca.Export(X509ContentType.Pfx, password));
        File.WriteAllBytes(Path.Combine(directory, "server.pfx"), Server.Export(X509ContentType.Pfx, password));
    }

    public static LocalPki Load(string directory, string? password = null)
    {
        var ca = X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(directory, "ca.pfx"), password,
            X509KeyStorageFlags.EphemeralKeySet);
        var server = X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(directory, "server.pfx"), password,
            X509KeyStorageFlags.EphemeralKeySet);
        return new LocalPki(ca, server);
    }

    /// <summary>SHA-256 fingerprint used for client-side pinning.</summary>
    public static string Fingerprint(X509Certificate2 cert) => Convert.ToHexString(SHA256.HashData(cert.RawData));

    /// <summary>
    /// Validates a client certificate against the local CA only (custom root trust),
    /// so a certificate from any public CA is rejected — spec v2 §7.1.
    /// </summary>
    public bool ValidateDeviceCertificate(X509Certificate2? client)
    {
        if (client is null) return false;

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(Ca);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;

        if (!chain.Build(client)) return false;

        var eku = client.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault();
        return eku is null || eku.EnhancedKeyUsages.Cast<Oid>().Any(o => o.Value == "1.3.6.1.5.5.7.3.2");
    }
}
