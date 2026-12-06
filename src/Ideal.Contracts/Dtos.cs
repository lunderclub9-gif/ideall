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

    /// <summary>unprovisioned | pending | ready — see SetupStatusDto.</summary>
    public string SetupState { get; set; } = "ready";
}

// ---------- First-run setup ----------

public sealed class SetupStatusDto
{
    /// <summary>unprovisioned | pending | ready</summary>
    public string State { get; set; } = "unprovisioned";
    public string ServerId { get; set; } = "";
    public string DataDirectory { get; set; } = "";
    public bool MachineProtectionAvailable { get; set; }
    public string MachineProtection { get; set; } = "aucune";
    public bool PendingSetup { get; set; }
}

public sealed class SetupBeginResultDto
{
    public string SetupId { get; set; } = "";

    /// <summary>Shown exactly once. Only the wrapped form is ever stored.</summary>
    public string RecoveryCode { get; set; } = "";
    public bool AdoptsLegacyKey { get; set; }
}

public sealed class SetupConfirmResultDto
{
    public bool Ok { get; set; }
    public string ServerId { get; set; } = "";
    public string Message { get; set; } = "";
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

public sealed class ClientDto
{
    public string Id { get; set; } = ""; public string Name { get; set; } = "";
    public string? Email { get; set; } public string? Phone { get; set; }
    public string? Address { get; set; } public string? Notes { get; set; }
    public long CreatedAtUtc { get; set; } public long UpdatedAtUtc { get; set; } public long? DeletedAtUtc { get; set; }
}

public sealed class SupplierDto
{
    public string Id { get; set; } = ""; public string Name { get; set; } = "";
    public string? Email { get; set; } public string? Phone { get; set; }
    public string? Address { get; set; } public string? Notes { get; set; }
    public long CreatedAtUtc { get; set; } public long UpdatedAtUtc { get; set; } public long? DeletedAtUtc { get; set; }
}

public sealed class EmployeeDto
{
    public string Id { get; set; } = ""; public string FirstName { get; set; } = ""; public string LastName { get; set; } = "";
    public string? JobTitle { get; set; } public string? Email { get; set; } public string? Phone { get; set; } public string? Address { get; set; }
    public string? EmergencyName { get; set; } public string? EmergencyPhone { get; set; } public string? BankDetails { get; set; }
    public string? InsuranceDetails { get; set; } public string? PhotoBlobId { get; set; } public string Status { get; set; } = "active"; public string? Notes { get; set; }
    public long CreatedAtUtc { get; set; } public long UpdatedAtUtc { get; set; } public long? DeletedAtUtc { get; set; }
}
public sealed class ConstructionSiteDto
{
    public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string? Address { get; set; } public string? City { get; set; } public string? PostalCode { get; set; }
    public double? Latitude { get; set; } public double? Longitude { get; set; } public string? Notes { get; set; } public string Status { get; set; } = "active"; public int Progress { get; set; }
    public long CreatedAtUtc { get; set; } public long UpdatedAtUtc { get; set; } public long? DeletedAtUtc { get; set; }
}
public sealed class ProjectDto
{
    public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string? ClientId { get; set; } public string? SiteId { get; set; } public string? ManagerEmployeeId { get; set; }
    public long? StartDateUtc { get; set; } public long? EndDateUtc { get; set; } public double? Budget { get; set; } public string? Currency { get; set; } public string Status { get; set; } = "planned"; public int Progress { get; set; } public string? Notes { get; set; }
    public long CreatedAtUtc { get; set; } public long UpdatedAtUtc { get; set; } public long? DeletedAtUtc { get; set; }
}
public sealed class ProjectTeamMemberDto { public string ProjectId { get; set; } = ""; public string EmployeeId { get; set; } = ""; public string? Role { get; set; } public bool IsLeader { get; set; } }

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


// ---------- Pairing ----------

public sealed class PairingBeginResultDto
{
    public string PairingId { get; set; } = "";
    public string Code { get; set; } = "";
    public string ShortAuthenticationString { get; set; } = "";
    public long ExpiresAtUtc { get; set; }
    public string ServerFingerprint { get; set; } = "";
    public string ServerHost { get; set; } = "";
    public int ServerPort { get; set; }
    public string ServerId { get; set; } = "";
}

public sealed class PairingClaimResultDto
{
    public bool Ok { get; set; }
    public string DeviceId { get; set; } = "";
    public string ShortAuthenticationString { get; set; } = "";
    public string CertificatePfxBase64 { get; set; } = "";
    public string Message { get; set; } = "";
    public string CaCertificateBase64 { get; set; } = "";
    public string ServerFingerprint { get; set; } = "";
    public string ServerHost { get; set; } = "";
    public int ServerPort { get; set; }
    public string ServerId { get; set; } = "";
}


public sealed class EntityAttachmentDto
{
    public string Id { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string EntityId { get; set; } = "";
    public string Name { get; set; } = "";
    public string BlobHash { get; set; } = "";
    public long SizeBytes { get; set; }
    public string? Mime { get; set; }
    public long CreatedAtUtc { get; set; }
    public string? CreatedByDevice { get; set; }
    public string? ContentBase64 { get; set; }
}


public sealed class ContractDto
{
    public string Id { get; set; } = ""; public string? ContractNumber { get; set; } public string? ClientId { get; set; }
    public string? ProjectId { get; set; } public string? SiteId { get; set; } public string Title { get; set; } = "";
    public string Status { get; set; } = "draft"; public double? Amount { get; set; } public string? Currency { get; set; }
    public long? StartDateUtc { get; set; } public long? EndDateUtc { get; set; } public string? Notes { get; set; }
    public long CreatedAtUtc { get; set; } public long UpdatedAtUtc { get; set; } public long? DeletedAtUtc { get; set; }
}


public sealed class FinancialInvoiceDto
{
    public string Id { get; set; } = ""; public string InvoiceType { get; set; } = ""; public string? InvoiceNumber { get; set; }
    public string? ClientId { get; set; } public string? ContractId { get; set; } public string? ProjectId { get; set; }
    public string Status { get; set; } = ""; public decimal HtAmount { get; set; } public decimal TvaRate { get; set; }
    public decimal TvaAmount { get; set; } public decimal TtcAmount { get; set; } public decimal PaidAmount { get; set; }
    public decimal OutstandingAmount { get; set; } public string Currency { get; set; } = "DZD";
    public long? IssuedAtUtc { get; set; } public long? DueAtUtc { get; set; } public string? Notes { get; set; }
    public long CreatedAtUtc { get; set; } public long UpdatedAtUtc { get; set; } public long? DeletedAtUtc { get; set; }
}
public sealed class InvoicePaymentDto
{
    public string Id { get; set; } = ""; public string InvoiceId { get; set; } = ""; public decimal Amount { get; set; }
    public long PaidAtUtc { get; set; } public string? Method { get; set; } public string? Reference { get; set; }
    public string? Notes { get; set; } public long CreatedAtUtc { get; set; }
}
public sealed class InvoiceLineDto
{
    public string Id { get; set; } = ""; public string InvoiceId { get; set; } = ""; public string Description { get; set; } = "";
    public decimal Quantity { get; set; } public decimal UnitPriceHt { get; set; } public decimal LineTotalHt { get; set; } public int Position { get; set; }
}


public sealed class FleetAssetDto
{
    public string Id { get; set; } = ""; public string AssetType { get; set; } = ""; public string Name { get; set; } = "";
    public string? Registration { get; set; } public string? Make { get; set; } public string? Model { get; set; } public string? SerialNumber { get; set; }
    public string OwnershipType { get; set; } = "company"; public string? OwnerName { get; set; } public string? AssignedEmployeeId { get; set; }
    public string? ProjectId { get; set; } public string Status { get; set; } = "available"; public long? MaintenanceDueUtc { get; set; }
    public long? InsuranceExpiryUtc { get; set; } public long? InspectionExpiryUtc { get; set; } public long? PurchaseDateUtc { get; set; }
    public decimal? PurchaseValue { get; set; } public string? Notes { get; set; } public long CreatedAtUtc { get; set; }
    public long UpdatedAtUtc { get; set; } public long? DeletedAtUtc { get; set; }
}
public sealed class AssetExpenseDto
{
    public string Id { get; set; } = ""; public string AssetId { get; set; } = ""; public decimal Amount { get; set; }
    public long ExpenseDateUtc { get; set; } public string Category { get; set; } = ""; public string? Supplier { get; set; }
    public string? Notes { get; set; } public long CreatedAtUtc { get; set; }
}


public sealed class CalendarReminderDto
{
    public string Id { get; set; } = ""; public string Title { get; set; } = ""; public string? Description { get; set; }
    public long StartAtUtc { get; set; } public long? EndAtUtc { get; set; } public string? SourceType { get; set; }
    public string? SourceId { get; set; } public string? EventType { get; set; } public long CreatedAtUtc { get; set; }
    public long UpdatedAtUtc { get; set; } public long? DeletedAtUtc { get; set; }
    public string Rrule { get; set; } = "ONCE"; public string TimeZoneId { get; set; } = "UTC";
    public string Priority { get; set; } = "normal"; public string? Category { get; set; } public string LabelsJson { get; set; } = "[]";
}
public sealed class CalendarEventDto
{
    public string OccurrenceId { get; set; } = ""; public string RuleId { get; set; } = ""; public string Title { get; set; } = "";
    public string? Description { get; set; } public long DueAtUtc { get; set; } public string Status { get; set; } = "";
    public long? SnoozedUntilUtc { get; set; } public string? SourceType { get; set; } public string? SourceId { get; set; }
    public string? EventType { get; set; } public string? NotificationId { get; set; } public string? NotificationStatus { get; set; }
}
public sealed class NotificationDto
{
    public string Id { get; set; } = ""; public string OccurrenceId { get; set; } = ""; public string Title { get; set; } = "";
    public string? Body { get; set; } public long DueAtUtc { get; set; } public string Status { get; set; } = "";
    public long? ReadAtUtc { get; set; } public long CreatedAtUtc { get; set; }
}


public sealed class TaskDto
{
    public string Id { get; set; } = ""; public string Title { get; set; } = "";
    public string? Description { get; set; } public long? DueAtUtc { get; set; }
    public string Priority { get; set; } = "normal"; public string? Category { get; set; }
    public string Status { get; set; } = "open"; public string? ReminderId { get; set; }
    public long CreatedAtUtc { get; set; } public long UpdatedAtUtc { get; set; }
    public long? CompletedAtUtc { get; set; } public long? ArchivedAtUtc { get; set; }
    public long? DeletedAtUtc { get; set; }
}
public sealed class TaskHistoryDto
{
    public string Id { get; set; } = ""; public string TaskId { get; set; } = "";
    public string Action { get; set; } = ""; public string DetailsJson { get; set; } = "";
    public long CreatedAtUtc { get; set; }
}

public sealed class ReminderHistoryDto
{
    public string Id { get; set; } = ""; public string RuleId { get; set; } = "";
    public string? OccurrenceId { get; set; } public string Action { get; set; } = "";
    public string DetailsJson { get; set; } = ""; public long CreatedAtUtc { get; set; }
}
