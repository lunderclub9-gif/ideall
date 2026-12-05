using Ideal.Backup;
using Microsoft.Extensions.Logging;

namespace Ideal.Server;

/// <summary>
/// Daily encrypted backup with a catch-up run when the machine was off at the scheduled
/// time (spec v2 §8.1). Explicit start/stop instead of BackgroundService so the server
/// controls the lifecycle and can report readiness.
/// </summary>
public sealed class BackupScheduler(
    BackupManager backups,
    ServerState state,
    ServerBootstrap bootstrap,
    int retention,
    ILogger<BackupScheduler> log)
{
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _loop = LoopAsync(_cts.Token);
    }

    public async Task StopAsync()
    {
        _cts?.Cancel();
        if (_loop is not null)
        {
            try { await _loop.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false);
        await RunOnceAsync("startup", ct).ConfigureAwait(false);

        while (!ct.IsCancellationRequested)
        {
            var delay = TimeUntilNext(DateTimeOffset.Now, 2);
            log.LogInformation("Prochaine sauvegarde dans {Delay}", delay);
            await Task.Delay(delay, ct).ConfigureAwait(false);
            await RunOnceAsync("scheduled", ct).ConfigureAwait(false);
        }
    }

    public Task<object?> RunOnceAsync(string trigger, CancellationToken ct = default)
    {
        try
        {
            var outcome = backups.Create(bootstrap.Dek, trigger);
            backups.ApplyRetention(retention);

            state.LastBackupFile = outcome.File;
            state.LastBackupAtUtc = outcome.Manifest.CreatedAtUtc;
            state.LastBackupState = outcome.Verified ? "réussie et vérifiée" : "écrite mais non vérifiée";

            log.LogInformation("Sauvegarde {File} ({Size} octets, {Docs} documents, méthode {Method})",
                outcome.File, outcome.SizeBytes, outcome.Manifest.DocumentCount, outcome.Manifest.SnapshotMethod);

            return Task.FromResult<object?>(new
            {
                file = outcome.File,
                sha256 = outcome.Sha256,
                sizeBytes = outcome.SizeBytes,
                documentCount = outcome.Manifest.DocumentCount,
                snapshotMethod = outcome.Manifest.SnapshotMethod,
                verified = outcome.Verified
            });
        }
        catch (Exception ex)
        {
            state.LastBackupState = "échec : " + ex.Message;
            log.LogError(ex, "Sauvegarde échouée");
            throw;
        }
    }

    private static TimeSpan TimeUntilNext(DateTimeOffset now, int hour)
    {
        var next = new DateTimeOffset(now.Year, now.Month, now.Day, hour, 0, 0, now.Offset);
        if (next <= now) next = next.AddDays(1);
        return next - now;
    }
}
