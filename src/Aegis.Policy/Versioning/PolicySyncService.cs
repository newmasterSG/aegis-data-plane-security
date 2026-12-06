using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Aegis.Policy.PolicyEvaluator;

namespace Aegis.Policy.Versioning;

/// <summary>
/// Keeps OPA on the active policy version: at startup (bootstrapping version 1 if needed) and every
/// <see cref="OpaOptions.SyncInterval"/>. OPA loses API-published policies on restart; until this loop re-publishes,
/// decisions fail closed (503), never open.
/// </summary>
internal sealed class PolicySyncService(
    IServiceScopeFactory scopeFactory,
    ActivePolicyTracker tracker,
    IOptions<OpaOptions> options,
    ILogger<PolicySyncService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // One outstanding read, reused across iterations, so a sync request is never swallowed.
        Task<bool>? syncRequest = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<PolicyVersionService>().EnsureSyncedAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // OPA or Postgres down: requests already fail closed; keep trying.
                logger.LogError(ex, "Policy sync with OPA failed; retrying in {Interval}", options.Value.SyncInterval);
            }

            // Sleep until the next interval, or until a decision saw the wrong version.
            syncRequest ??= tracker.SyncRequests.ReadAsync(stoppingToken).AsTask();
            try
            {
                var woke = await Task.WhenAny(Task.Delay(options.Value.SyncInterval, stoppingToken), syncRequest).ConfigureAwait(false);
                if (woke == syncRequest)
                {
                    syncRequest = null;
                }

                await woke.ConfigureAwait(false); // surfaces cancellation
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}
