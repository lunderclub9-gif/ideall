using Ideal.Contracts;

namespace Ideal.Server;

/// <summary>Mutable runtime state surfaced to the desktop through IPC.</summary>
public sealed class ServerState
{
    public string ServerId { get; init; } = "";
    public string Version { get; init; } = "0.1.0";
    public bool ServiceRunning { get; set; } = true;
    public long StartedAtUtc { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public int HttpsPort { get; init; }
    public string ServerHost { get; init; } = "";
    public string ServerCertificateFingerprint { get; init; } = "";
    public string DataDirectory { get; init; } = "";
    public long LastSyncAtUtc { get; set; }
    public long PendingSyncOperations { get; set; }
    public string DatabaseState { get; set; } = "saine";
    public string? LastBackupFile { get; set; }
    public long LastBackupAtUtc { get; set; }
    public string LastBackupState { get; set; } = "aucune";
    public bool RemoteAccessConfigured { get; set; }
    public string SetupState { get; set; } = "ready";
    public int DocumentCount { get; set; }
    public int DeviceCount { get; set; }

    public ServerStatusDto ToDto() => new()
    {
        ServerId = ServerId,
        Version = Version,
        ProtocolVersion = Protocol.Version,
        ServiceRunning = ServiceRunning,
        StartedAtUtc = StartedAtUtc,
        UptimeSeconds = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - StartedAtUtc) / 1000,
        HttpsPort = HttpsPort,
        DataDirectory = DataDirectory,
        DocumentCount = DocumentCount,
        DeviceCount = DeviceCount,
        LastSyncAtUtc = LastSyncAtUtc,
        PendingSyncOperations = PendingSyncOperations,
        DatabaseState = DatabaseState,
        LastBackupFile = LastBackupFile,
        LastBackupAtUtc = LastBackupAtUtc,
        LastBackupState = LastBackupState,
        RemoteAccessConfigured = RemoteAccessConfigured,
        SetupState = SetupState
    };
}
