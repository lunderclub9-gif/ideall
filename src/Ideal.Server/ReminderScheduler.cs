using Ideal.Data;
using Microsoft.Extensions.Logging;

namespace Ideal.Server;

/// <summary>
/// Materializes recurring reminder occurrences into the durable SQLite queue. It runs
/// immediately at startup and then once per minute, using an overlap window so downtime
/// does not lose occurrences. The unique occurrence key makes every pass idempotent.
/// Native toast delivery is a separate user-session component and is not performed here.
/// </summary>
public sealed class ReminderScheduler(CalendarService calendar, ILogger<ReminderScheduler> log)
{
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public void Start()
    {
        if (_loop is not null) return;
        _cts = new CancellationTokenSource();
        _loop = RunAsync(_cts.Token);
    }

    public async Task StopAsync()
    {
        _cts?.Cancel();
        if (_loop is not null)
        {
            try { await _loop.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        _cts?.Dispose();
        _cts = null;
        _loop = null;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                var created = calendar.MaterializeRecurringOccurrences(
                    now.AddDays(-30).ToUnixTimeMilliseconds(),
                    now.AddDays(90).ToUnixTimeMilliseconds());
                if (created > 0)
                    log.LogInformation("Occurrences de rappels matérialisées : {Count}", created);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Échec de matérialisation des rappels récurrents");
            }

            await Task.Delay(TimeSpan.FromMinutes(1), ct).ConfigureAwait(false);
        }
    }
}
