using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ideal.Contracts;

namespace Ideal.Ipc;

/// <summary>
/// Thin client for the IDEAL server pipe. Used by the WPF shell, the tray supervisor and
/// the CLI. It never opens the database: the server is the only writer (spec v2 §2.3).
/// </summary>
public sealed class IpcClient(string? token = null) : IDisposable
{
    private NamedPipeClientStream? _pipe;
    private Stream? _stream;

    public string? Token { get; private set; } = token;

    public static string DefaultTokenPath
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("IDEAL_DATA_DIR");
            var root = string.IsNullOrWhiteSpace(env)
                ? (OperatingSystem.IsWindows()
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "IDEAL")
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ideal"))
                : env;
            return Path.Combine(root, "keys", "ipc.token");
        }
    }

    public async Task ConnectAsync(int timeoutMs = 3000, CancellationToken ct = default)
    {
        Token ??= File.Exists(DefaultTokenPath) ? File.ReadAllText(DefaultTokenPath).Trim() : "";
        if (Token.Length == 0)
            throw new InvalidOperationException(Strings.Jeton_IPC_introuvable___le_serveur_n_est_39);

        _pipe = new NamedPipeClientStream(".", Protocol.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await _pipe.ConnectAsync(timeoutMs, ct).ConfigureAwait(false);
        _stream = _pipe;

        var hello = await CallAsync("auth", new JsonObject { ["token"] = Token }, ct).ConfigureAwait(false);
        if (!hello.Ok) throw new UnauthorizedAccessException(hello.Error ?? Strings.Authentification_IPC_refus_e_40);
    }

    public async Task<IpcReply> CallAsync(string method, JsonNode? args = null, CancellationToken ct = default)
    {
        if (_stream is null) throw new InvalidOperationException(Strings.IPC_non_connect_41);

        var envelope = new IpcEnvelope { Method = method, Args = args };
        await IpcFraming.WriteAsync(_stream, JsonSerializer.Serialize(envelope, IpcFraming.JsonOptions), ct)
            .ConfigureAwait(false);

        var raw = await IpcFraming.ReadAsync(_stream, ct).ConfigureAwait(false)
                  ?? throw new IOException(Strings.Le_serveur_a_ferm__la_connexion_42);

        return JsonSerializer.Deserialize<IpcReply>(raw, IpcFraming.JsonOptions) ?? new IpcReply { Ok = false };
    }

    public async Task<T?> CallAsync<T>(string method, JsonNode? args = null, CancellationToken ct = default)
    {
        var reply = await CallAsync(method, args, ct).ConfigureAwait(false);
        if (!reply.Ok) throw new InvalidOperationException($"{reply.Code}: {reply.Error}");
        return reply.Result is null ? default : reply.Result.Deserialize<T>(IpcFraming.JsonOptions);
    }

    public Task<ServerStatusDto?> StatusAsync(CancellationToken ct = default) => CallAsync<ServerStatusDto>("status", null, ct);

    public async Task<bool> IsServerRunningAsync(CancellationToken ct = default)
    {
        try
        {
            using var probe = new IpcClient();
            await probe.ConnectAsync(800, ct).ConfigureAwait(false);
            var reply = await probe.CallAsync("status", null, ct).ConfigureAwait(false);
            return reply.Ok;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        _stream?.Dispose();
        _pipe?.Dispose();
    }
}
