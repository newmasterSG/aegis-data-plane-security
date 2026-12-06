using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Aegis.Licensing;

/// <summary>Never Unhealthy: restarting Aegis does not fix a license. Says nothing about the customer (/health is public).</summary>
internal sealed class LicenseHealthCheck(ILicenseProvider licenses) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var status = licenses.Current.Status;
        var description = $"License status: {status.ToString().ToLowerInvariant()}.";
        return Task.FromResult(status is LicenseStatus.Valid or LicenseStatus.Missing // no license: Community
            ? HealthCheckResult.Healthy(description)
            : HealthCheckResult.Degraded(description));
    }
}
