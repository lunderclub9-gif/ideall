using System.Text.Json.Serialization;

namespace Ideal.Contracts;

// ---------- IPC envelope ----------

public sealed class IpcEnvelope
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Method { get; set; } = "";
    public System.Text.Json.Nodes.JsonNode? Args { get; set; }
}

public sealed class IpcReply
{
    public string Id { get; set; } = "";
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public string? Code { get; set; }
    public System.Text.Json.Nodes.JsonNode? Result { get; set; }
}

// ---------- Status ----------

public sealed class ServerStatusDto
{
    public string ServerId { get; set; } = "";
    public string Version { get; set; } = "";
    public string ProtocolVersion { get; set; } = Protocol.Version;
    public bool ServiceRunning { get; set; }
    public long StartedAtUtc { get; set; }
    public long UptimeSeconds { get; set; }
    public int HttpsPort { get; set; }
    public string DataDirectory { get; set; } = "";
    public int DocumentCount { get; set; }
    public int DeviceCount { get; set; }
    public long LastSyncAtUtc { get; set; }
    public long PendingSyncOperations { get; set; }
    public string DatabaseState { get; set; } = "inconnu";
    public string? LastBackupFile { get; set; }
    public long LastBackupAtUtc { get; set; }
    public string LastBackupState { get; set; } = "aucune";
    public bool RemoteAccessConfigured { get; set; }
}

// ---------- Documents ----------

public sealed class DocumentDto
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Folder { get; set; }
    public string? DocType { get; set; }
    public int Rev { get; set; }
    public long Seq { get; set; }
    public long UpdatedAtUtc { get; set; }
    public long? DeletedAtUtc { get; set; }
    public string CreatedByDevice { get; set; } = "";
}

public sealed class ChangeDto
{
    public long Seq { get; set; }
    public string EntityType { get; set; } = "document";
    public string EntityId { get; set; } = "";
    public string Op { get; set; } = "";
    public int Rev { get; set; }
    public string DeviceId { get; set; } = "";
    public DocumentDto? Document { get; set; }
    public long CreatedAtUtc { get; set; }
}

public sealed class PullResultDto
{
    public long NextSeq { get; set; }
    public bool HasMore { get; set; }
    public List<ChangeDto> Changes { get; set; } = new();
}

// ---------- Push ----------

public sealed class PushOperation
{
    public string OpId { get; set; } = "";
    public string EntityType { get; set; } = "document";
    public string EntityId { get; set; } = "";
    public string Op { get; set; } = "";           // create | update | delete
    public int BaseRev { get; set; }
    public string DeviceId { get; set; } = "";
    public string? Title { get; set; }
    public string? Folder { get; set; }
    public string? DocType { get; set; }
    public long ClientTimeUtc { get; set; }
}

public sealed class PushResultItem
{
    public string OpId { get; set; } = "";
    public string Status { get; set; } = "";       // applied | duplicate | conflict | rejected
    public long Seq { get; set; }
    public int Rev { get; set; }
    public string? ConflictId { get; set; }
    public DocumentDto? ServerDocument { get; set; }
    public string? Code { get; set; }
    public string? Message { get; set; }
}

public sealed class PushResultDto
{
    public List<PushResultItem> Results { get; set; } = new();
    public long ServerSeq { get; set; }
}

// ---------- Handshake ----------

public sealed class HandshakeDto
{
    public string ServerId { get; set; } = "";
    public string ServerName { get; set; } = "";
    public string ServerVersion { get; set; } = "";
    public string ProtocolVersion { get; set; } = Protocol.Version;
    public string MinClientVersion { get; set; } = Protocol.MinClientVersion;
    public long ServerTimeUtc { get; set; }
    public int DocumentCount { get; set; }
    public long CurrentSeq { get; set; }
}

// ---------- Backup ----------

public sealed class BackupResultDto
{
    [JsonPropertyName("file")] public string File { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long SizeBytes { get; set; }
    public long CreatedAtUtc { get; set; }
    public int DocumentCount { get; set; }
    public bool Verified { get; set; }
}

public sealed class RestoreResultDto
{
    public bool Ok { get; set; }
    public int DocumentCount { get; set; }
    public int ChangeCount { get; set; }
    public string? BackupFile { get; set; }
    public string? SafetyCopyPath { get; set; }
    public string? Message { get; set; }
}
