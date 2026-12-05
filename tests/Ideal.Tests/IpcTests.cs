using System.Text;
using Ideal.Contracts;
using Ideal.Ipc;
using Ideal.Server;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ideal.Tests;

/// <summary>
/// Proves the desktop channel end to end: token authentication, status retrieval and
/// rejection of a wrong token. On this Linux host NamedPipeServerStream is backed by Unix
/// domain sockets, so the Windows ACL layer is NOT exercised here (see PHASE0_RESULTS.md).
/// </summary>
public sealed class IpcTests : IDisposable
{
    private readonly TempDatabase _db = new();
    private readonly string _dataDir;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _serverTask;
    private const string Token = "phase0-test-token-0123456789";

    public IpcTests()
    {
        _dataDir = _db.Directory;
        Directory.CreateDirectory(Path.Combine(_dataDir, "keys"));
        File.WriteAllText(Path.Combine(_dataDir, "keys", "ipc.token"), Token);
        Environment.SetEnvironmentVariable("IDEAL_DATA_DIR", _dataDir);

        _db.Documents.Create("doc-1", "Contrat A", "Clients", "Contrat", "device-a");

        var state = new ServerState { ServerId = "test-server", HttpsPort = 8443, DataDirectory = _dataDir, DocumentCount = 1 };
        var server = new IpcServer(state, _db.Documents,
            () => Encoding.UTF8.GetBytes(Token),
            _ => Task.FromResult<object?>(null),
            NullLogger<IpcServer>.Instance);

        _serverTask = server.RunAsync(_cts.Token);
    }

    [Fact]
    public async Task Client_authenticates_and_reads_status()
    {
        using var client = new IpcClient();
        await client.ConnectAsync(4000);

        var status = await client.StatusAsync();

        Assert.NotNull(status);
        Assert.Equal("test-server", status!.ServerId);
        Assert.Equal(Protocol.Version, status.ProtocolVersion);
        Assert.Equal(8443, status.HttpsPort);
    }

    [Fact]
    public async Task Client_lists_documents_without_touching_the_database()
    {
        using var client = new IpcClient();
        await client.ConnectAsync(4000);

        var documents = await client.CallAsync<List<DocumentDto>>("document.list");

        Assert.NotNull(documents);
        Assert.Contains(documents!, d => d.Title == "Contrat A");
    }

    [Fact]
    public async Task Wrong_token_is_refused()
    {
        using var client = new IpcClient("mauvais-jeton");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => client.ConnectAsync(4000));
    }

    [Fact]
    public async Task Unknown_method_returns_error_code_not_crash()
    {
        using var client = new IpcClient();
        await client.ConnectAsync(4000);

        var reply = await client.CallAsync("inexistant");

        Assert.False(reply.Ok);
        Assert.Equal(ErrorCodes.NotFound, reply.Code);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _serverTask.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        Environment.SetEnvironmentVariable("IDEAL_DATA_DIR", null);
        _db.Dispose();
        _cts.Dispose();
    }
}
