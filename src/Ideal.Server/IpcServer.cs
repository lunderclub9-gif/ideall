using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ideal.Contracts;
using Ideal.Data;
using Microsoft.Extensions.Logging;

namespace Ideal.Server;

/// <summary>
/// The desktop/tray channel (spec v2 §2.4): named pipe, length-prefixed JSON, and an
/// install-time token that any other local process does not have. On Windows the pipe
/// additionally carries an ACL; on Linux (CI) the token is the only control, which is
/// why it is compared in constant time and never logged.
///
/// In first-run mode (<paramref name="setup"/> is set) the only accepted methods are
/// <c>setup.*</c> and <c>status</c>. Documents, backups and sync stay unreachable until the
/// owner has finished provisioning — an unconfigured install is not a working install.
/// </summary>
public sealed class IpcServer(
    ServerState state,
    DocumentService? documents,
    Func<byte[]> getToken,
    Func<string, Task<object?>> backupCommand,
    ILogger<IpcServer> log,
    SetupService? setup = null,
    PairingService? pairing = null,
    ClientService? clients = null,
    SupplierService? suppliers = null)
{
    private readonly byte[] _token = getToken();
    private readonly PairingService? _pairing = pairing;

    public async Task RunAsync(CancellationToken ct)
    {
        log.LogInformation("IPC endpoint ready on pipe {Pipe}", Protocol.PipeName);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var pipe = new System.IO.Pipes.NamedPipeServerStream(
                    Protocol.PipeName,
                    System.IO.Pipes.PipeDirection.InOut,
                    10,
                    System.IO.Pipes.PipeTransmissionMode.Byte,
                    System.IO.Pipes.PipeOptions.Asynchronous);

                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                _ = HandleAsync(pipe, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "IPC accept loop error");
                await Task.Delay(250, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task HandleAsync(System.IO.Pipes.NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using (pipe)
        {
            try
            {
                // Step 1: authenticate before answering anything.
                var hello = await IpcFraming.ReadAsync(pipe, ct).ConfigureAwait(false);
                if (hello is null) return;

                var envelope = JsonSerializer.Deserialize<IpcEnvelope>(hello, IpcFraming.JsonOptions);
                var presented = envelope?.Args?["token"]?.GetValue<string>() ?? "";
                var helloSid = envelope?.Args?["ownerSid"]?.GetValue<string>();
                if (helloSid is not null) setup?.CaptureOwnerSid(helloSid);
                if (!Authenticate(presented))
                {
                    await ReplyAsync(pipe, new IpcReply
                    {
                        Id = envelope?.Id ?? "",
                        Ok = false,
                        Code = ErrorCodes.Unauthorized,
                        Error = "Jeton local invalide."
                    }, ct).ConfigureAwait(false);
                    return;
                }

                await ReplyAsync(pipe, new IpcReply
                {
                    Id = envelope!.Id,
                    Ok = true,
                    Result = JsonNode.Parse("{\"authenticated\":true}")
                }, ct).ConfigureAwait(false);

                // Step 2: serve requests until the client disconnects.
                while (!ct.IsCancellationRequested)
                {
                    var raw = await IpcFraming.ReadAsync(pipe, ct).ConfigureAwait(false);
                    if (raw is null) return;

                    var request = JsonSerializer.Deserialize<IpcEnvelope>(raw, IpcFraming.JsonOptions);
                    var reqSid = request?.Args?["ownerSid"]?.GetValue<string>();
                    if (reqSid is not null) setup?.CaptureOwnerSid(reqSid);
                    var reply = await DispatchAsync(request!, ct).ConfigureAwait(false);
                    await ReplyAsync(pipe, reply, ct).ConfigureAwait(false);

                    // Only now is it safe to stop the setup loop and let the host start the
                    // real server: the client already has its confirmation.
                    setup?.AnnounceProvisioned();
                }
            }
            catch (IOException) { /* client vanished */ }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                log.LogError(ex, "IPC handler failed");
            }
        }
    }

    private bool Authenticate(string presented)
    {
        var a = Encoding.UTF8.GetBytes(presented);
        return a.Length == _token.Length && CryptographicOperations.FixedTimeEquals(a, _token);
    }

    private async Task<IpcReply> DispatchAsync(IpcEnvelope request, CancellationToken ct)
    {
        try
        {
            if (setup is not null) return DispatchSetup(request);

            if (request.Method.StartsWith("setup.", StringComparison.Ordinal))
            {
                return new IpcReply
                {
                    Id = request.Id, Ok = false, Code = ErrorCodes.SetupAlreadyDone,
                    Error = Strings.IDEAL_est_d_j__configur_14
                };
            }

            if (_pairing is not null && request.Method.StartsWith("pairing.", StringComparison.Ordinal))
            {
                return DispatchPairing(request);
            }

            JsonNode? result = request.Method switch
            {
                "status" => JsonSerializer.SerializeToNode(state.ToDto(), IpcFraming.JsonOptions),
                "document.list" => JsonSerializer.SerializeToNode(
                    documents!.List().Select(DocumentService.ToDto).ToList(), IpcFraming.JsonOptions),
                "document.create" => JsonSerializer.SerializeToNode(
                    DocumentService.ToDto(documents!.Create(
                        ArgString(request, "id") ?? Guid.NewGuid().ToString("N"),
                        RequireArg(request, "title"),
                        ArgString(request, "folder"),
                        ArgString(request, "docType"),
                        "local").ServerDocument), IpcFraming.JsonOptions),
                "document.update" => JsonSerializer.SerializeToNode(
                    DocumentService.ToDto(documents!.Update(
                        RequireArg(request, "id"),
                        ArgString(request, "title"),
                        ArgString(request, "folder"),
                        ArgString(request, "docType"),
                        ArgInt(request, "baseRev"),
                        "local").ServerDocument), IpcFraming.JsonOptions),
                "document.delete" => JsonSerializer.SerializeToNode(
                    DocumentService.ToDto(documents!.Delete(
                        RequireArg(request, "id"), ArgInt(request, "baseRev"), "local").ServerDocument), IpcFraming.JsonOptions),
                "client.list" => JsonSerializer.SerializeToNode(clients!.List().Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "client.create" => JsonSerializer.SerializeToNode(ToDto(clients!.Create(
                    RequireArg(request, "name"), ArgString(request,"email"), ArgString(request,"phone"), ArgString(request,"address"), ArgString(request,"notes"))), IpcFraming.JsonOptions),
                "client.update" => JsonSerializer.SerializeToNode(ToDto(clients!.Update(
                    RequireArg(request,"id"), RequireArg(request,"name"), ArgString(request,"email"), ArgString(request,"phone"), ArgString(request,"address"), ArgString(request,"notes")) ?? throw new KeyNotFoundException("Client introuvable.")), IpcFraming.JsonOptions),
                "client.delete" => JsonSerializer.SerializeToNode(new { deleted = clients!.SoftDelete(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "supplier.list" => JsonSerializer.SerializeToNode(suppliers!.List().Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "supplier.create" => JsonSerializer.SerializeToNode(ToDto(suppliers!.Create(
                    RequireArg(request, "name"), ArgString(request,"email"), ArgString(request,"phone"), ArgString(request,"address"), ArgString(request,"notes"))), IpcFraming.JsonOptions),
                "supplier.update" => JsonSerializer.SerializeToNode(ToDto(suppliers!.Update(
                    RequireArg(request,"id"), RequireArg(request,"name"), ArgString(request,"email"), ArgString(request,"phone"), ArgString(request,"address"), ArgString(request,"notes")) ?? throw new KeyNotFoundException("Fournisseur introuvable.")), IpcFraming.JsonOptions),
                "supplier.delete" => JsonSerializer.SerializeToNode(new { deleted = suppliers!.SoftDelete(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "document.count" => JsonSerializer.SerializeToNode(new { count = documents!.Count() }, IpcFraming.JsonOptions),
                "conflict.count" => JsonSerializer.SerializeToNode(new { count = documents!.CountConflicts() }, IpcFraming.JsonOptions),
                "backup.create" => JsonSerializer.SerializeToNode(await backupCommand("create"), IpcFraming.JsonOptions),
                "backup.last" => JsonSerializer.SerializeToNode(new
                {
                    file = state.LastBackupFile,
                    atUtc = state.LastBackupAtUtc,
                    state = state.LastBackupState
                }, IpcFraming.JsonOptions),
                "echo" => request.Args,
                _ => null
            };

            if (result is null)
            {
                return new IpcReply
                {
                    Id = request.Id, Ok = false, Code = ErrorCodes.NotFound,
                    Error = $"Methode inconnue : {request.Method}"
                };
            }

            return new IpcReply { Id = request.Id, Ok = true, Result = result };
        }
        catch (Exception ex)
        {
            log.LogError(ex, "IPC method {Method} failed", request.Method);
            return new IpcReply { Id = request.Id, Ok = false, Code = ErrorCodes.Internal, Error = ex.Message };
        }
    }

    private IpcReply DispatchPairing(IpcEnvelope request)
    {
        switch (request.Method)
        {
            case "pairing.begin":
            {
                var result = _pairing!.Begin(ArgString(request, "deviceName"), out var error);
                return result is null
                    ? Fail(request, ErrorCodes.PairingRejected, error)
                    : Ok(request, result);
            }

            case "pairing.claim":
            {
                var result = _pairing!.Claim(
                    ArgString(request, "pairingId"),
                    ArgString(request, "code"),
                    ArgString(request, "sas"),
                    ArgString(request, "deviceName"),
                    out var error);
                if (result is null)
                    return Fail(request, ErrorCodes.PairingRejected, error);

                state.DeviceCount = documents?.CountDevices() ?? state.DeviceCount;
                return Ok(request, result);
            }

            case "pairing.cancel":
            {
                if (!_pairing!.Cancel(ArgString(request, "pairingId"), out var error))
                    return Fail(request, ErrorCodes.PairingRejected, error);
                return Ok(request, new { cancelled = true });
            }

            default:
                return Fail(request, ErrorCodes.NotFound, $"Methode inconnue : {request.Method}");
        }
    }

    /// <summary>First-run surface: no documents, no backups, no sync — only provisioning.</summary>
    private IpcReply DispatchSetup(IpcEnvelope request)
    {
        switch (request.Method)
        {
            case "status":
            {
                var status = setup!.Status();
                return Ok(request, new ServerStatusDto
                {
                    ServerId = status.ServerId,
                    Version = state.Version,
                    ProtocolVersion = Protocol.Version,
                    ServiceRunning = true,
                    DataDirectory = status.DataDirectory,
                    DatabaseState = "en attente de configuration",
                    SetupState = status.State
                });
            }

            case "setup.status":
                return Ok(request, setup!.Status());

            case "setup.begin":
            {
                var result = setup!.Begin(ArgString(request, "passphrase"), ArgString(request, "confirmation"), out var error);
                return result is null
                    ? Fail(request, ErrorCodes.SetupRejected, error)
                    : Ok(request, result);
            }

            case "setup.confirm":
            {
                if (!setup!.Confirm(ArgString(request, "setupId"), ArgString(request, "code"), out var error))
                    return Fail(request, ErrorCodes.SetupRejected, error);

                return Ok(request, new SetupConfirmResultDto
                {
                    Ok = true,
                    ServerId = setup.Status().ServerId,
                    Message = "Configuration terminee."
                });
            }

            case "setup.cancel":
            {
                if (!setup!.Cancel(ArgString(request, "setupId"), out var error))
                    return Fail(request, ErrorCodes.SetupRejected, error);

                return Ok(request, new { cancelled = true });
            }

            default:
                return Fail(request, ErrorCodes.SetupRequired,
                    "Le serveur doit etre configure avant toute autre operation.");
        }
    }

    private static string? ArgString(IpcEnvelope request, string name) =>
        request.Args?[name]?.GetValue<string>();

    private static ClientDto ToDto(ClientRecord r) => new() { Id=r.Id, Name=r.Name, Email=r.Email, Phone=r.Phone, Address=r.Address, Notes=r.Notes, CreatedAtUtc=r.CreatedAtUtc, UpdatedAtUtc=r.UpdatedAtUtc, DeletedAtUtc=r.DeletedAtUtc };
    private static SupplierDto ToDto(SupplierRecord r) => new() { Id=r.Id, Name=r.Name, Email=r.Email, Phone=r.Phone, Address=r.Address, Notes=r.Notes, CreatedAtUtc=r.CreatedAtUtc, UpdatedAtUtc=r.UpdatedAtUtc, DeletedAtUtc=r.DeletedAtUtc };
    private static string RequireArg(IpcEnvelope request, string name) =>
        ArgString(request, name) is { Length: > 0 } value
            ? value
            : throw new ArgumentException($"Argument requis : {name}");

    private static int ArgInt(IpcEnvelope request, string name) =>
        request.Args?[name]?.GetValue<int>() ?? throw new ArgumentException($"Argument requis : {name}");

    private static IpcReply Ok(IpcEnvelope request, object result) => new()
    {
        Id = request.Id,
        Ok = true,
        Result = JsonSerializer.SerializeToNode(result, IpcFraming.JsonOptions)
    };

    private static IpcReply Fail(IpcEnvelope request, string code, string? error) => new()
    {
        Id = request.Id, Ok = false, Code = code, Error = error
    };

    private static async Task ReplyAsync(Stream stream, IpcReply reply, CancellationToken ct)
    {
        await IpcFraming.WriteAsync(stream, JsonSerializer.Serialize(reply, IpcFraming.JsonOptions), ct).ConfigureAwait(false);
    }
}
