using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Aegis.Policy.PolicyEvaluator;

internal sealed class OpaHealthCheck(IHttpClientFactory httpClientFactory) : IHealthCheck
{
    public const string ClientName = "aegis.opa.health";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = httpClientFactory.CreateClient(ClientName);
            using var response = await client.GetAsync("health", cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? HealthCheckResult.Healthy("OPA is reachable.")
                : new HealthCheckResult(context.Registration.FailureStatus, $"OPA returned {(int)response.StatusCode}.");
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "OPA is unreachable.", ex);
        }
    }
}
