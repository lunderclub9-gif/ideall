using Ideal.Contracts;
using Ideal.Data;
using Ideal.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ideal.Sync;

public static class SyncEndpoints
{
    /// <summary>
    /// Maps /v1 endpoints. Every endpoint except /v1/health requires a device
    /// certificate signed by the local CA (enforced by the middleware in Program.cs;
    /// this method re-reads it so a misconfiguration cannot silently open the API).
    /// </summary>
    public static void MapSyncEndpoints(this IEndpointRouteBuilder app, SyncService sync, LocalPki pki,
        ServerRuntimeInfo info, Action<long> onSyncSuccess)
    {
        app.MapGet("/v1/health", () => Results.Ok(new
        {
            status = "ok",
            version = info.ServerVersion,
            protocol = Protocol.Version
        }));

        app.MapPost("/v1/sync/handshake", async (HttpContext ctx) =>
        {
            var deviceId = await RequireDevice(ctx, pki);
            if (deviceId is null) return Results.Unauthorized();

            return Results.Ok(sync.Handshake(info.ServerId, info.ServerName, info.ServerVersion));
        });

        app.MapGet("/v1/sync/changes", async (HttpContext ctx, long since, int? limit) =>
        {
            var deviceId = await RequireDevice(ctx, pki);
            if (deviceId is null) return Results.Unauthorized();

            var result = sync.Pull(since, limit ?? Protocol.MaxChangeBatch);
            onSyncSuccess(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            return Results.Ok(result);
        });

        app.MapPost("/v1/sync/push", async (HttpContext ctx, PushRequest request) =>
        {
            var deviceId = await RequireDevice(ctx, pki);
            if (deviceId is null) return Results.Unauthorized();

            // The certificate identity wins over anything the body claims.
            foreach (var op in request.Operations) op.DeviceId = deviceId;

            var result = sync.Push(request.Operations);
            onSyncSuccess(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            return Results.Ok(result);
        });
    }

    private static async Task<string?> RequireDevice(HttpContext ctx, LocalPki pki)
    {
        var cert = await ctx.Connection.GetClientCertificateAsync();
        if (!pki.ValidateDeviceCertificate(cert)) return null;

        var deviceId = DeviceAuth.ExtractDeviceId(cert);
        return string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
    }
}

public sealed record PushRequest(List<PushOperation> Operations);

public sealed record ServerRuntimeInfo(string ServerId, string ServerName, string ServerVersion);

/// <summary>Rejected-op helper kept next to the protocol code for readability.</summary>
public static class SyncErrors
{
    public static IResult Refused(string code, string message) =>
        Results.Json(new { code, message }, statusCode: StatusCodes.Status400BadRequest);
}
