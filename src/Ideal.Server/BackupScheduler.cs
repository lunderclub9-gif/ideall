using Ideal.Contracts;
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
            backups.ApplyRetention(TimeSpan.FromDays(retention));
            var externalCopies = 0;
            foreach (var target in BackupManager.FindExternalTargets())
            {
                try
                {
                    var copy = backups.CopyToExternal(outcome.File, target);
                    BackupManager.ApplyRetentionInDirectory(target, TimeSpan.FromDays(retention));
                    externalCopies++;
                    log.LogInformation("Copie de sauvegarde externe v\u00E9rifi\u00E9e : {Path}", copy);
                }
                catch (Exception externalError)
                {
                    log.LogWarning(externalError, "Copie de sauvegarde externe ignor\u00E9e pour {Target}", target);
                }
            }

            state.LastBackupFile = outcome.File;
            state.LastBackupAtUtc = outcome.Manifest.CreatedAtUtc;
            state.LastBackupState = outcome.Verified ? Strings.r_ussie_et_v_rifi_e_10 : Strings.crite_mais_non_v_rifi_e_11;

            log.LogInformation("Sauvegarde {File} ({Size} octets, {Docs} documents, methode {Method})",
                outcome.File, outcome.SizeBytes, outcome.Manifest.DocumentCount, outcome.Manifest.SnapshotMethod);

            return Task.FromResult<object?>(new
            {
                file = outcome.File,
                sha256 = outcome.Sha256,
                sizeBytes = outcome.SizeBytes,
                documentCount = outcome.Manifest.DocumentCount,
                snapshotMethod = outcome.Manifest.SnapshotMethod,
                verified = outcome.Verified,
                externalCopies
            });
        }
        catch (Exception ex)
        {
            state.LastBackupState = Strings.chec_12 + ex.Message;
            log.LogError(ex, Strings.Sauvegarde__chou_e_13);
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
