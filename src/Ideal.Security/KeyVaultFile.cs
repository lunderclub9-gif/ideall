using Ideal.Contracts;
using System.Security.Cryptography;
using System.Text;

namespace Ideal.Security;

public enum KeySlotKind : byte
{
    Passphrase = 1,
    Recovery = 2,
    Machine = 3
}

/// <summary>
/// On-disk key container (spec v2 §7.2). Version 2 stores *named slots* so a protector can
/// be added or rotated without changing the reader; the Phase 0 format (two length-prefixed
/// wraps, passphrase then recovery) is still readable so an existing install upgrades in
/// place instead of losing its data key.
///
/// The data key itself is never stored here in clear: every slot is an independent wrap.
/// </summary>
public sealed class KeyVaultFile
{
    public const int CurrentVersion = 2;
    public const string FileName = "keyvault.bin";

    private static ReadOnlySpan<byte> Magic => "IDKV2"u8;
    private const int MaxSlotBytes = 8 * 1024;

    private readonly List<Slot> _slots = [];

    public sealed record Slot(KeySlotKind Kind, string Name, byte[] Payload);

    public IReadOnlyList<Slot> Slots => _slots;

    public bool HasSlot(KeySlotKind kind) => _slots.Any(s => s.Kind == kind);

    /// <summary>
    /// Builds a vault for an EXISTING data key. Never generate a new key here: wrapping a
    /// fresh random key is the defect (B-4) that makes every backup unrestorable.
    /// </summary>
    public static KeyVaultFile Create(ReadOnlySpan<byte> dek, string passphrase, string recoveryCode,
        IDataKeyProtector? machineProtector)
    {
        if (dek.Length != 32) throw new ArgumentException(Strings.La_cl__de_donn_es_doit_faire_32_octets_3, nameof(dek));

        var file = new KeyVaultFile();
        file.AddOrReplace(new Slot(KeySlotKind.Passphrase, "passphrase", WrappedKey.Wrap(dek, passphrase).ToBytes()));
        // The recovery wrap is keyed on the normalized code (no separators): the owner will
        // type it with spaces or dashes, and that must still unlock.
        file.AddOrReplace(new Slot(KeySlotKind.Recovery, "recovery",
            WrappedKey.Wrap(dek, RecoveryCode.Normalize(recoveryCode)).ToBytes()));

        if (machineProtector is { IsAvailable: true })
            file.AddOrReplace(new Slot(KeySlotKind.Machine, machineProtector.Name, machineProtector.Protect(dek)));

        return file;
    }

    public void AddOrReplace(Slot slot)
    {
        if (slot.Payload.Length > MaxSlotBytes)
            throw new ArgumentException(Strings.Emplacement_de_cl__trop_volumineux_4, nameof(slot));

        var index = _slots.FindIndex(s => s.Kind == slot.Kind && s.Name == slot.Name);
        if (index >= 0) _slots[index] = slot;
        else _slots.Add(slot);
    }

    public byte[]? UnlockWithPassphrase(string passphrase) => UnwrapArgon(KeySlotKind.Passphrase, passphrase);

    public byte[]? UnlockWithRecovery(string code)
    {
        var normalized = RecoveryCode.Normalize(code);
        // Phase 0 vaults wrapped the code verbatim (dashes included), so try both forms.
        return UnwrapArgon(KeySlotKind.Recovery, normalized) ?? UnwrapArgon(KeySlotKind.Recovery, code);
    }

    public byte[]? UnlockWithMachine(IDataKeyProtector protector)
    {
        var slot = _slots.FirstOrDefault(s => s.Kind == KeySlotKind.Machine);
        if (slot is null) return null;

        var dek = protector.TryUnprotect(slot.Payload);
        return dek is { Length: 32 } ? dek : null;
    }

    private byte[]? UnwrapArgon(KeySlotKind kind, string secret)
    {
        if (string.IsNullOrEmpty(secret)) return null;

        foreach (var slot in _slots.Where(s => s.Kind == kind))
        {
            try
            {
                var dek = WrappedKey.FromBytes(slot.Payload).TryUnwrap(secret);
                if (dek is not null) return dek;
            }
            catch (CryptographicException)
            {
                // A corrupt slot must not prevent trying the next wrap (recovery after damage).
            }
        }

        return null;
    }

    // ---------- persistence ----------

    public void Save(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        // Write-then-rename: a power cut must never leave a half-written vault, because the
        // only copy of the data key would then be unreadable.
        var temporary = path + ".new";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(Magic);
            writer.Write(CurrentVersion);
            writer.Write(_slots.Count);

            foreach (var slot in _slots)
            {
                writer.Write((byte)slot.Kind);
                var name = Encoding.UTF8.GetBytes(slot.Name);
                writer.Write(name.Length);
                writer.Write(name);
                writer.Write(slot.Payload.Length);
                writer.Write(slot.Payload);
            }

            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        SecureFile.RestrictPermissions(temporary);
        File.Move(temporary, path, overwrite: true);
    }

    public static KeyVaultFile Load(string path) => Parse(File.ReadAllBytes(path));

    public static KeyVaultFile? TryLoad(string path) => File.Exists(path) ? Load(path) : null;

    public static KeyVaultFile Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) throw new CryptographicException(Strings.Coffre_de_cl_s_vide_5);
        return data.Length >= 5 && data[..5].SequenceEqual(Magic) ? ParseCurrent(data) : ParsePhase0(data);
    }

    private static KeyVaultFile ParseCurrent(ReadOnlySpan<byte> data)
    {
        using var stream = new MemoryStream(data.ToArray(), writable: false);
        using var reader = new BinaryReader(stream);

        if (!reader.ReadBytes(5).AsSpan().SequenceEqual(Magic))
            throw new CryptographicException(Strings.En_t_te_de_coffre_invalide_6);

        var version = reader.ReadInt32();
        if (version != CurrentVersion)
            throw new CryptographicException($"Version de coffre non prise en charge : {version}.");

        var count = reader.ReadInt32();
        if (count is < 1 or > 16)
            throw new CryptographicException("Nombre d'emplacements de cle invalide.");

        var file = new KeyVaultFile();
        for (var i = 0; i < count; i++)
        {
            var kind = (KeySlotKind)reader.ReadByte();

            var nameLength = reader.ReadInt32();
            if (nameLength is < 0 or > 128) throw new CryptographicException("Nom d'emplacement invalide.");
            var name = Encoding.UTF8.GetString(reader.ReadBytes(nameLength));

            var length = reader.ReadInt32();
            if (length is < 0 or > MaxSlotBytes) throw new CryptographicException("Emplacement de cle invalide.");
            var payload = reader.ReadBytes(length);
            if (payload.Length != length) throw new CryptographicException("Coffre de cles tronque.");

            file._slots.Add(new Slot(kind, name, payload));
        }

        return file;
    }

    /// <summary>Phase 0 layout: int32 length + WrappedKey(passphrase), then the same for recovery.</summary>
    private static KeyVaultFile ParsePhase0(ReadOnlySpan<byte> data)
    {
        using var stream = new MemoryStream(data.ToArray(), writable: false);
        using var reader = new BinaryReader(stream);

        var file = new KeyVaultFile();
        try
        {
            file._slots.Add(new Slot(KeySlotKind.Passphrase, "passphrase", ReadBlock(reader)));
            if (stream.Position < stream.Length)
                file._slots.Add(new Slot(KeySlotKind.Recovery, "recovery", ReadBlock(reader)));

            // Validate that the payloads really are wraps, so a truncated or foreign file is
            // rejected here rather than at unlock time on a replacement PC.
            foreach (var slot in file._slots) WrappedKey.FromBytes(slot.Payload);
        }
        catch (EndOfStreamException)
        {
            throw new CryptographicException("Coffre de cles illisible.");
        }

        return file;
    }

    private static byte[] ReadBlock(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        if (length is < 1 or > MaxSlotBytes) throw new CryptographicException("Emplacement de cle invalide.");
        return reader.ReadBytes(length);
    }
}
