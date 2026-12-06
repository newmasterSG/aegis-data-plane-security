using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Licensing;

/// <summary>Loads the license before the server starts listening, then keeps it current.</summary>
internal sealed class LicenseRefreshService(
    LicenseSynchronizer synchronizer,
    IOptions<LicenseOptions> options,
    TimeProvider timeProvider,
    ILogger<LicenseRefreshService> logger) : BackgroundService
{
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await TrySyncAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.ReloadInterval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await TrySyncAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task TrySyncAsync(CancellationToken ct)
    {
        try
        {
            await synchronizer.SyncAsync(ct);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            // Database down: keep what is in memory (or "not loaded", which denies) and try again.
            logger.LogError(ex, "Reading the license state failed; retrying in {Interval}", options.Value.ReloadInterval);
        }
    }
}
