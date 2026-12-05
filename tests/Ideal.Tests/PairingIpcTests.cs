using System.Security.Cryptography;
using System.Text;
using Ideal.Contracts;
using System.Text.Json;
using Ideal.Ipc;
using Ideal.Security;
using Ideal.Server;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ideal.Tests;

public sealed class PairingIpcTests : IDisposable
{
    private readonly TempDatabase _db = new();
    private readonly string _dataDir;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _serverTask;
    private const string Token = "phase0-test-token-0123456789";
    private readonly LocalPki _pki;
    private readonly PairingService _pairing;

    public PairingIpcTests()
    {
        _dataDir = _db.Directory;
        Directory.CreateDirectory(Path.Combine(_dataDir, "keys"));
        File.WriteAllText(Path.Combine(_dataDir, "keys", "ipc.token"), Token);
        Environment.SetEnvironmentVariable("IDEAL_DATA_DIR", _dataDir);

        _pki = LocalPki.Create("test-server");
        _pairing = new PairingService(_pki, _db.Documents, NullLogger<PairingService>.Instance);

        var state = new ServerState { ServerId = "test-server", HttpsPort = 8443, DataDirectory = _dataDir, DocumentCount = 0 };
        var server = new IpcServer(state, _db.Documents,
            () => Encoding.UTF8.GetBytes(Token),
            _ => Task.FromResult<object?>(null),
            NullLogger<IpcServer>.Instance,
            null,
            _pairing);

        _serverTask = server.RunAsync(_cts.Token);
    }

    [Fact]
    public async Task Pairing_begin_and_claim_over_ipc()
    {
        using var client = new IpcClient();
        await client.ConnectAsync(4000);

        var beginReply = await client.CallAsync("pairing.begin", new System.Text.Json.Nodes.JsonObject { ["deviceName"] = "Téléphone" });
        Assert.True(beginReply.Ok);
        var begin = beginReply.Result!.Deserialize<PairingBeginResultDto>(Ideal.Contracts.IpcFraming.JsonOptions)!;
        Assert.False(string.IsNullOrWhiteSpace(begin.Code));

        var claimReply = await client.CallAsync("pairing.claim", new System.Text.Json.Nodes.JsonObject
        {
            ["pairingId"] = begin.PairingId,
            ["code"] = begin.Code,
            ["sas"] = begin.ShortAuthenticationString,
            ["deviceName"] = "Téléphone"
        });
        Assert.True(claimReply.Ok);
        var claim = claimReply.Result!.Deserialize<PairingClaimResultDto>(Ideal.Contracts.IpcFraming.JsonOptions)!;
        Assert.True(claim.Ok);
        Assert.Equal(1, _db.Documents.CountDevices());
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