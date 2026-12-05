using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Ideal.Contracts;
using Ideal.Data;
using Ideal.Security;
using Microsoft.Extensions.Logging;

namespace Ideal.Server;

/// <summary>
/// Device pairing over the local channel (spec v2 §6.3, §6.6, §7.1).
///
/// The desktop (or tray) starts a pairing session and shows a one-time code plus a
/// short authentication string (SAS). The claiming device presents the code; on
/// success the server issues a device certificate signed by the local CA and
/// registers the device. The probe certificate flow remains available for CI.
/// </summary>
public sealed class PairingService(
    LocalPki pki,
    DocumentService documents,
    ILogger<PairingService> log) : IDisposable
{
    private const int MaxClaimAttempts = 5;
    private static readonly TimeSpan PendingLifetime = PairingCode.DefaultLifetime;

    private readonly object _gate = new();
    private PendingPairing? _pending;

    public PairingBeginResultDto? Begin(string? deviceName, out string? error)
    {
        error = null;

        lock (_gate)
        {
            if (_pending is not null && !IsExpired(_pending))
            {
                error = Strings.Un_appairage_est_d_j__en_cours_15;
                return null;
            }

            if (_pending is not null)
            {
                _pending = null;
            }

            var name = string.IsNullOrWhiteSpace(deviceName) ? "Appareil" : deviceName!.Trim();
            if (name.Length > 64)
            {
                error = "Nom d'appareil trop long.";
                return null;
            }

            var code = PairingCode.Generate();
            var sas = GenerateSas();
            var pending = new PendingPairing(Guid.NewGuid().ToString("N"), code, sas, name, DateTimeOffset.UtcNow);

            _pending = pending;

            log.LogInformation("Appairage prepare (appareil : {Name}, expire {Expires:O})", name, code.ExpiresAt);

            return new PairingBeginResultDto
            {
                PairingId = pending.Id,
                Code = code.Code,
                ShortAuthenticationString = sas,
                ExpiresAtUtc = code.ExpiresAt.ToUnixTimeMilliseconds()
            };
        }
    }

    public PairingClaimResultDto? Claim(string? pairingId, string? code, string? sas, string? deviceName, out string? error)
    {
        error = null;

        lock (_gate)
        {
            var pending = _pending;
            if (pending is null || !string.Equals(pending.Id, pairingId, StringComparison.Ordinal))
            {
                error = "Aucun appairage en cours.";
                return null;
            }

            if (IsExpired(pending))
            {
                _pending = null;
                error = Strings.L_appairage_a_expir___Recommencez_16;
                return null;
            }

            var candidateCode = code ?? string.Empty;
            var result = pending.Code.TryClaim(candidateCode);
            if (result != PairingResult.Accepted)
            {
                if (result == PairingResult.LockedOut)
                {
                    _pending = null;
                    error = Strings.Trop_de_tentatives___l_appairage_a__t__a_17;
                }
                else if (result == PairingResult.Expired)
                {
                    _pending = null;
                    error = Strings.L_appairage_a_expir___Recommencez_16;
                }
                else
                {
                    error = "Code d'appairage incorrect.";
                }

                return null;
            }

            // SAS check happens after the code is consumed so a wrong SAS still
            // counts as a failed attempt (no oracle on the SAS alone).
            var presentedSas = Encoding.UTF8.GetBytes(sas ?? string.Empty);
            var expectedSas = Encoding.UTF8.GetBytes(pending.Sas);
            if (presentedSas.Length != expectedSas.Length ||
                !CryptographicOperations.FixedTimeEquals(presentedSas, expectedSas))
            {
                _pending = null;
                error = Strings.Cha_ne_d_authentification_courte__SAS__i_18;
                return null;
            }

            var finalName = string.IsNullOrWhiteSpace(deviceName) ? pending.DeviceName : deviceName!.Trim();

            try
            {
                var deviceId = Guid.NewGuid().ToString("N")[..12];
                using var cert = pki.IssueDeviceCertificate(deviceId, finalName);
                var pfxBytes = cert.Export(X509ContentType.Pfx);
                var fingerprint = LocalPki.Fingerprint(cert);

                documents.RegisterDevice(deviceId, finalName, fingerprint);

                log.LogInformation("Appareil appaire : {DeviceId} ({Name})", deviceId, finalName);

                _pending = null;

                return new PairingClaimResultDto
                {
                    Ok = true,
                    DeviceId = deviceId,
                    ShortAuthenticationString = pending.Sas,
                    CertificatePfxBase64 = Convert.ToBase64String(pfxBytes),
                    CaCertificateBase64 = Convert.ToBase64String(pki.Ca.Export(X509ContentType.Cert)),
                    Message = Strings.Appairage_termin_19
                };
            }
            catch (Exception ex)
            {
                log.LogError(ex, Strings.chec_de_l__mission_du_certificat_d_appa_20);
                _pending = null;
                error = Strings.Impossible_d__mettre_le_certificat_d_app_21;
                return null;
            }
        }
    }

    public bool Cancel(string? pairingId, out string? error)
    {
        error = null;

        lock (_gate)
        {
            if (_pending is null || !string.Equals(_pending.Id, pairingId, StringComparison.Ordinal))
            {
                error = "Aucun appairage en cours.";
                return false;
            }

            _pending = null;
            return true;
        }
    }

    public void Dispose()
    {
        lock (_gate) { _pending = null; }
    }

    private static bool IsExpired(PendingPairing pending) =>
        DateTimeOffset.UtcNow > pending.Code.ExpiresAt;

    private static string GenerateSas()
    {
        // Six digits, grouped for readability: "123 456".
        var value = RandomNumberGenerator.GetInt32(0, 1_000_000);
        return (value / 1000).ToString("D3") + " " + (value % 1000).ToString("D3");
    }

    private sealed class PendingPairing(
        string id, PairingCode code, string sas, string deviceName, DateTimeOffset createdAt)
    {
        public string Id { get; } = id;
        public PairingCode Code { get; } = code;
        public string Sas { get; } = sas;
        public string DeviceName { get; } = deviceName;
        public DateTimeOffset CreatedAt { get; } = createdAt;
    }
}