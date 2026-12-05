using System.Security.Cryptography.X509Certificates;
using Ideal.Contracts;
using Ideal.Data;
using Ideal.Security;

namespace Ideal.Sync;

/// <summary>
/// Server-side sync authority. Applies pushes in a deterministic order and assigns the
/// sequence numbers devices pull by (spec v2 §5.1–§5.4).
/// </summary>
public sealed class SyncService(DocumentService documents)
{
    public HandshakeDto Handshake(string serverId, string serverName, string serverVersion) => new()
    {
        ServerId = serverId,
        ServerName = serverName,
        ServerVersion = serverVersion,
        ProtocolVersion = Protocol.Version,
        MinClientVersion = Protocol.MinClientVersion,
        ServerTimeUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        DocumentCount = documents.Count(),
        CurrentSeq = documents.CurrentSeq()
    };

    public PullResultDto Pull(long sinceSeq, int limit)
    {
        limit = Math.Clamp(limit, 1, Protocol.MaxChangeBatch);
        var changes = documents.ChangesSince(sinceSeq, limit + 1).ToList();
        var hasMore = changes.Count > limit;
        if (hasMore) changes.RemoveAt(changes.Count - 1);

        return new PullResultDto
        {
            Changes = changes,
            HasMore = hasMore,
            NextSeq = changes.Count == 0 ? sinceSeq : changes[^1].Seq
        };
    }

    public PushResultDto Push(IEnumerable<PushOperation> operations)
    {
        var results = new List<PushResultItem>();

        foreach (var op in operations.Take(Protocol.MaxPushBatch))
        {
            if (string.IsNullOrWhiteSpace(op.OpId) || string.IsNullOrWhiteSpace(op.EntityId) ||
                string.IsNullOrWhiteSpace(op.DeviceId))
            {
                results.Add(new PushResultItem
                {
                    OpId = op.OpId ?? "",
                    Status = "rejected",
                    Code = ErrorCodes.Validation,
                    Message = "Champ obligatoire manquant."
                });
                continue;
            }

            ApplyOutcome outcome = op.Op switch
            {
                "create" => documents.Create(op.EntityId, op.Title ?? "(sans titre)", op.Folder, op.DocType, op.DeviceId, op.OpId),
                "update" => documents.Update(op.EntityId, op.Title, op.Folder, op.DocType, op.BaseRev, op.DeviceId, op.OpId),
                "delete" => documents.Delete(op.EntityId, op.BaseRev, op.DeviceId, op.OpId),
                _ => new ApplyOutcome("rejected", 0, 0, null, null)
            };

            results.Add(new PushResultItem
            {
                OpId = op.OpId,
                Status = outcome.Status,
                Seq = outcome.Seq,
                Rev = outcome.Rev,
                ConflictId = outcome.ConflictId,
                ServerDocument = outcome.ServerDocument is null ? null : DocumentService.ToDto(outcome.ServerDocument),
                Code = outcome.Status == "conflict" ? ErrorCodes.Conflict : null,
                Message = outcome.Status switch
                {
                    "conflict" => "Conflit détecté : la version du serveur diffère. Aucune donnée n'a été écrasée.",
                    "rejected" => "Opération refusée.",
                    "duplicate" => "Opération déjà appliquée.",
                    _ => null
                }
            });
        }

        return new PushResultDto { Results = results, ServerSeq = documents.CurrentSeq() };
    }
}

/// <summary>Request-level device authentication on top of mTLS.</summary>
public static class DeviceAuth
{
    public static string? ExtractDeviceId(X509Certificate2? certificate)
    {
        if (certificate is null) return null;
        var subject = certificate.Subject;
        var open = subject.LastIndexOf('[');
        var close = subject.LastIndexOf(']');
        if (open >= 0 && close > open) return subject[(open + 1)..close];
        return null;
    }
}
