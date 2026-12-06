using Aegis.Contracts.Abstractions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Aegis.Providers;

/// <summary>
/// Reports whether a model backend answers its liveness endpoint. A dead backend reports
/// <see cref="HealthStatus.Degraded"/> rather than Unhealthy by default: the gateway can still serve
/// routes on other providers.
/// </summary>
internal sealed class ModelProviderHealthCheck(IChatModelProvider provider) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var reachable = await provider.PingAsync(cancellationToken).ConfigureAwait(false);
        return reachable
            ? HealthCheckResult.Healthy($"{provider.Name} is reachable.")
            : new HealthCheckResult(context.Registration.FailureStatus, $"{provider.Name} did not answer its liveness probe.");
    }
}
