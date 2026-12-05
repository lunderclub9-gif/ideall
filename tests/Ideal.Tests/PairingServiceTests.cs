using Ideal.Data;
using Ideal.Security;
using Ideal.Server;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ideal.Tests;

public sealed class PairingServiceTests
{
    [Fact]
    public void Begin_and_claim_issues_certificate_and_registers_device()
    {
        using var db = new TempDatabase();
        var pki = LocalPki.Create("test-server");
        using var service = new PairingService(pki, db.Documents, NullLogger<PairingService>.Instance);

        var begin = service.Begin("Téléphone test", out var beginError);
        Assert.NotNull(begin);
        Assert.Null(beginError);
        Assert.False(string.IsNullOrWhiteSpace(begin!.Code));
        Assert.False(string.IsNullOrWhiteSpace(begin.ShortAuthenticationString));

        var claim = service.Claim(begin.PairingId, begin.Code, begin.ShortAuthenticationString, null, out var claimError);
        Assert.NotNull(claim);
        Assert.Null(claimError);
        Assert.True(claim!.Ok);
        Assert.False(string.IsNullOrWhiteSpace(claim.DeviceId));
        Assert.False(string.IsNullOrWhiteSpace(claim.CertificatePfxBase64));

        // Certificate must validate against the local CA.
        var pfxBytes = Convert.FromBase64String(claim.CertificatePfxBase64);
        using var cert = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(pfxBytes, null);
        Assert.True(pki.ValidateDeviceCertificate(cert));

        // Device registered.
        Assert.Equal(1, db.Documents.CountDevices());
    }

    [Fact]
    public void Claim_with_wrong_sas_is_rejected()
    {
        using var db = new TempDatabase();
        var pki = LocalPki.Create("test-server");
        using var service = new PairingService(pki, db.Documents, NullLogger<PairingService>.Instance);

        var begin = service.Begin("Téléphone", out _);
        Assert.NotNull(begin);

        var claim = service.Claim(begin!.PairingId, begin.Code, "000 000", null, out var error);
        Assert.Null(claim);
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Equal(0, db.Documents.CountDevices());
    }

    [Fact]
    public void Claim_with_wrong_code_is_rejected()
    {
        using var db = new TempDatabase();
        var pki = LocalPki.Create("test-server");
        using var service = new PairingService(pki, db.Documents, NullLogger<PairingService>.Instance);

        var begin = service.Begin("Téléphone", out _);
        Assert.NotNull(begin);

        var claim = service.Claim(begin!.PairingId, "ZZZZZ ZZZZZ", begin.ShortAuthenticationString, null, out var error);
        Assert.Null(claim);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Second_begin_while_pending_is_rejected()
    {
        using var db = new TempDatabase();
        var pki = LocalPki.Create("test-server");
        using var service = new PairingService(pki, db.Documents, NullLogger<PairingService>.Instance);

        var first = service.Begin("A", out _);
        Assert.NotNull(first);
        var second = service.Begin("B", out var error);
        Assert.Null(second);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}