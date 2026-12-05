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
/// </summary>
public sealed class IpcServer(
    ServerState state,
    DocumentService documents,
    Func<byte[]> getToken,
    Func<string, Task<object?>> backupCommand,
    ILogger<IpcServer> log)
{
    private readonly byte[] _token = getToken();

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
                    var reply = await DispatchAsync(request!, ct).ConfigureAwait(false);
                    await ReplyAsync(pipe, reply, ct).ConfigureAwait(false);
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
            JsonNode? result = request.Method switch
            {
                "status" => JsonSerializer.SerializeToNode(state.ToDto(), IpcFraming.JsonOptions),
                "document.list" => JsonSerializer.SerializeToNode(
                    documents.List().Select(DocumentService.ToDto).ToList(), IpcFraming.JsonOptions),
                "document.count" => JsonSerializer.SerializeToNode(new { count = documents.Count() }, IpcFraming.JsonOptions),
                "conflict.count" => JsonSerializer.SerializeToNode(new { count = documents.CountConflicts() }, IpcFraming.JsonOptions),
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
                    Error = $"Méthode inconnue : {request.Method}"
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

    private static async Task ReplyAsync(Stream stream, IpcReply reply, CancellationToken ct)
    {
        await IpcFraming.WriteAsync(stream, JsonSerializer.Serialize(reply, IpcFraming.JsonOptions), ct).ConfigureAwait(false);
    }
}
