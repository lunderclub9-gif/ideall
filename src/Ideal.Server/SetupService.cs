using System.Security.Cryptography;
using System.Text;
using Ideal.Contracts;
using Ideal.Security;
using Microsoft.Extensions.Logging;

namespace Ideal.Server;

/// <summary>
/// First-run provisioning (spec v2 §7.2, §10.1). Two steps on purpose:
///   1. <see cref="Begin"/> validates the passphrase, generates the recovery code and holds
///      the wraps in memory only;
///   2. <see cref="Confirm"/> requires the owner to type the code back before anything is
///      written. That is what the spec means by "displayed once, must be re-entered": a
///      user who dismisses the screen cannot end up with a library nobody can restore.
///
/// Nothing is persisted until Confirm, and a failure leaves the install unprovisioned
/// rather than half-configured.
/// </summary>
public sealed class SetupService(ServerPaths paths, IDataKeyProtector? protector, ILogger<SetupService> log) : IDisposable
{
    private const int MaxConfirmAttempts = 5;
    private static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(30);

    private readonly object _gate = new();
    private PendingSetup? _pending;
    private bool _provisionedNow;

    /// <summary>Raised once the vault has been written; the host switches to normal mode.</summary>
    public event Action? Provisioned;

    public bool IsProvisioned => paths.IsProvisioned;
    public bool CaptureOwnerSid(string sid) => paths.CaptureOwnerSid(sid);
    public string? OwnerSid => paths.OwnerSid;

    public SetupStatusDto Status() => new()
    {
        State = IsProvisioned ? "ready" : _pending is null ? "unprovisioned" : "pending",
        ServerId = paths.ServerId,
        DataDirectory = paths.DataDirectory,
        MachineProtectionAvailable = protector is { IsAvailable: true },
        MachineProtection = protector?.Name ?? "aucune",
        PendingSetup = _pending is not null
    };

    public SetupBeginResultDto? Begin(string? passphrase, string? confirmation, out string? error)
    {
        error = null;

        lock (_gate)
        {
            if (paths.IsProvisioned)
            {
                error = Strings.IDEAL_est_d_j__configur__sur_ce_poste_31;
                return null;
            }

            if (_pending is not null)
            {
                if (!IsExpired(_pending))
                {
                    error = Strings.Une_configuration_est_d_j__en_cours_32;
                    return null;
                }

                Zeroize(_pending);
                _pending = null;
            }

            var policyErrors = PassphrasePolicy.Validate(passphrase, confirmation);
            if (policyErrors.Count > 0)
            {
                error = string.Join(" ", policyErrors);
                return null;
            }

            if (protector is not { IsAvailable: true })
            {
                error = Strings.La_protection_machine__DPAPI__est_indisp_33;
                return null;
            }

            byte[] dek = [];
            try
            {
                var adoptedLegacyKey = false;
                if (File.Exists(paths.LegacyDataKeyPath))
                {
                    // Phase 0 install: keep the key that already encrypts the database, then
                    // delete the permissions-only file once it is safely wrapped.
                    dek = File.ReadAllBytes(paths.LegacyDataKeyPath);
                    if (dek.Length != 32)
                    {
                        error = Strings.La_cl__h_rit_e__dek_bin__est_corrompue_34;
                        return null;
                    }

                    adoptedLegacyKey = true;
                }
                else
                {
                    dek = RandomNumberGenerator.GetBytes(32);
                }

                var code = RecoveryCode.Generate();
                var passphraseWrap = WrappedKey.Wrap(dek, passphrase!);
                var recoveryWrap = WrappedKey.Wrap(dek, RecoveryCode.Normalize(code));
                var machineBlob = protector.Protect(dek);

                _pending = new PendingSetup(Guid.NewGuid().ToString("N"), dek, code,
                    passphraseWrap, recoveryWrap, machineBlob, adoptedLegacyKey);

                // Ownership of the array moved into the pending setup; do not zero it below.
                dek = [];

                log.LogInformation("Configuration initiale preparee (protection machine : {Protection})", protector.Name);

                return new SetupBeginResultDto
                {
                    SetupId = _pending.Id,
                    RecoveryCode = code,
                    AdoptsLegacyKey = adoptedLegacyKey
                };
            }
            catch (Exception ex)
            {
                log.LogError(ex, Strings.chec_de_la_pr_paration_de_la_configurat_35);
                error = Strings.Impossible_de_prot_ger_la_cl__de_donn_es_36;
                return null;
            }
            finally
            {
                if (dek.Length > 0) CryptographicOperations.ZeroMemory(dek);
            }
        }
    }

    public bool Confirm(string? setupId, string? code, out string? error)
    {
        error = null;
        var provisionedNow = false;

        lock (_gate)
        {
            var pending = _pending;
            if (pending is null || !string.Equals(pending.Id, setupId, StringComparison.Ordinal))
            {
                error = "Aucune configuration en attente.";
                return false;
            }

            if (IsExpired(pending))
            {
                Zeroize(pending);
                _pending = null;
                error = Strings.La_configuration_a_expir___Recommencez_37;
                return false;
            }

            var presented = Encoding.UTF8.GetBytes(RecoveryCode.Normalize(code ?? ""));
            var expected = Encoding.UTF8.GetBytes(pending.NormalizedCode);
            if (presented.Length != expected.Length || !CryptographicOperations.FixedTimeEquals(presented, expected))
            {
                pending.Attempts++;
                if (pending.Attempts >= MaxConfirmAttempts)
                {
                    Zeroize(pending);
                    _pending = null;
                    error = Strings.Trop_de_tentatives___la_configuration_a_38;
                }
                else
                {
                    error = $"Code de recuperation incorrect ({MaxConfirmAttempts - pending.Attempts} tentative(s) restante(s)).";
                }

                return false;
            }

            try
            {
                var vault = new KeyVaultFile();
                vault.AddOrReplace(new KeyVaultFile.Slot(KeySlotKind.Passphrase, "passphrase", pending.PassphraseWrap.ToBytes()));
                vault.AddOrReplace(new KeyVaultFile.Slot(KeySlotKind.Recovery, "recovery", pending.RecoveryWrap.ToBytes()));
                vault.AddOrReplace(new KeyVaultFile.Slot(KeySlotKind.Machine, protector!.Name, pending.MachineBlob));
                vault.Save(paths.KeyVaultPath);

                EnsureUpdateSigningKey();

                if (pending.AdoptedLegacyKey && File.Exists(paths.LegacyDataKeyPath))
                    File.Delete(paths.LegacyDataKeyPath);

                log.LogInformation("Configuration initiale terminee : coffre ecrit, protection machine {Protection}", protector.Name);
                Zeroize(pending);
                _pending = null;
                provisionedNow = true;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Echec de l'enregistrement du coffre de cles");
                error = "Impossible d'enregistrer la configuration : " + ex.Message;
                return false;
            }
        }

        if (provisionedNow) _provisionedNow = true;
        return true;
    }

    /// <summary>
    /// Called by the IPC host AFTER the confirmation reply has been written: cancelling the
    /// setup loop any earlier closes the pipe mid-reply and the client sees a broken session.
    /// </summary>
    internal void AnnounceProvisioned()
    {
        if (!_provisionedNow) return;
        _provisionedNow = false;
        Provisioned?.Invoke();
    }

    public bool Cancel(string? setupId, out string? error)
    {
        lock (_gate)
        {
            if (_pending is null || !string.Equals(_pending.Id, setupId, StringComparison.Ordinal))
            {
                error = "Aucune configuration en attente.";
                return false;
            }

            Zeroize(_pending);
            _pending = null;
            error = null;
            return true;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_pending is null) return;
            Zeroize(_pending);
            _pending = null;
        }
    }

    private static bool IsExpired(PendingSetup pending) =>
        DateTimeOffset.UtcNow - pending.CreatedAt > PendingLifetime;

    private static void Zeroize(PendingSetup pending)
    {
        CryptographicOperations.ZeroMemory(pending.Dek);
        CryptographicOperations.ZeroMemory(pending.MachineBlob);
    }

    /// <summary>
    /// The update-signing key is part of the install identity (spec v2 §8.3). It is created
    /// with the vault so a restore on a new PC can verify backups with the same public key.
    /// </summary>
    private void EnsureUpdateSigningKey()
    {
        if (!File.Exists(paths.SigningKeyPath))
        {
            using var created = Ed25519Signer.Create();
            var seed = created.ExportSeed();
            File.WriteAllBytes(paths.SigningKeyPath, seed);
            SecureFile.RestrictPermissions(paths.SigningKeyPath);
            CryptographicOperations.ZeroMemory(seed);
        }

        using var signer = Ed25519Signer.FromSeed(File.ReadAllBytes(paths.SigningKeyPath));
        File.WriteAllBytes(paths.SigningPublicKeyPath, signer.ExportPublicKey());
    }

    private sealed class PendingSetup(
        string id, byte[] dek, string code, WrappedKey passphraseWrap, WrappedKey recoveryWrap,
        byte[] machineBlob, bool adoptedLegacyKey)
    {
        public string Id { get; } = id;
        public byte[] Dek { get; } = dek;
        public string Code { get; } = code;
        public string NormalizedCode { get; } = RecoveryCode.Normalize(code);
        public WrappedKey PassphraseWrap { get; } = passphraseWrap;
        public WrappedKey RecoveryWrap { get; } = recoveryWrap;
        public byte[] MachineBlob { get; } = machineBlob;
        public bool AdoptedLegacyKey { get; } = adoptedLegacyKey;
        public DateTimeOffset CreatedAt { get; } = DateTimeOffset.UtcNow;
        public int Attempts { get; set; }
    }
}
