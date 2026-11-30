using ExPerT.Options;
using Microsoft.Extensions.Options;

namespace ExPerT.Services;

public sealed class SupabaseBackgroundSyncService(
    SupabaseSyncService syncService,
    IOptions<SupabaseOptions> options,
    ILogger<SupabaseBackgroundSyncService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var cfg = options.Value;
        if (!cfg.IsConfigured)
        {
            logger.LogInformation("Supabase is not configured — running in pure local SQLite mode.");
            return;
        }

        // Wait briefly for startup initialization before running initial sync.
        await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);

        var intervalSeconds = Math.Clamp(cfg.AutoSyncIntervalSeconds, 10, 3600);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(intervalSeconds));

        await RunOnceAsync(stoppingToken);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunOnceAsync(stoppingToken);
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            var res = await syncService.SyncAllAsync(ct);
            if (res.Success && (res.PushedUsers + res.PushedCategories + res.PushedExpenses + res.PulledUsers + res.PulledCategories + res.PulledExpenses) > 0)
            {
                logger.LogInformation(
                    "Supabase background sync complete (pushed {PU}u/{PC}c/{PE}e, pulled {DU}u/{DC}c/{DE}e).",
                    res.PushedUsers, res.PushedCategories, res.PushedExpenses,
                    res.PulledUsers, res.PulledCategories, res.PulledExpenses);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Background sync iteration failed; will retry on next interval.");
        }
    }
}
