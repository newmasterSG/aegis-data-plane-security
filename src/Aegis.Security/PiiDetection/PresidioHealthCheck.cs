using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Aegis.Security.PiiDetection;

internal sealed class PresidioHealthCheck(IHttpClientFactory httpClientFactory) : IHealthCheck
{
    public const string ClientName = "aegis.presidio.health";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = httpClientFactory.CreateClient(ClientName);
            using var response = await client.GetAsync("health", cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? HealthCheckResult.Healthy("Presidio analyzer is reachable.")
                : new HealthCheckResult(context.Registration.FailureStatus, $"Presidio returned {(int)response.StatusCode}.");
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "Presidio analyzer is unreachable.", ex);
        }
    }
}
