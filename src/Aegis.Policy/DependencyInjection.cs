using Aegis.Contracts.Policy;
using Aegis.Policy.PolicyEvaluator;
using Aegis.Policy.Versioning;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Aegis.Policy;

public static class DependencyInjection
{
    /// <summary>
    /// Registers <see cref="IPolicyEngine"/> backed by Open Policy Agent (<c>Aegis:Policy:Opa</c>), policy versioning
    /// (<see cref="PolicyVersionService"/>, needs an <see cref="IPolicyVersionStore"/>) and, when
    /// <paramref name="enableSync"/> is true, the background service that keeps OPA on the active version.
    /// </summary>
    public static IServiceCollection AddAegisPolicy(this IServiceCollection services, IConfiguration configuration, bool enableSync = true)
    {
        services.AddOptions<OpaOptions>()
            .Bind(configuration.GetSection(OpaOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton<ActivePolicyTracker>();
        services.AddSingleton<IPolicyVersionGuard>(sp => sp.GetRequiredService<ActivePolicyTracker>());
        services.AddHttpClient<OpaPolicyEngine>(ConfigureClient);
        services.AddTransient<IPolicyEngine>(sp => sp.GetRequiredService<OpaPolicyEngine>());

        services.AddHttpClient<OpaPolicyAdmin>((sp, client) =>
        {
            ConfigureClient(sp, client);
            client.Timeout = TimeSpan.FromSeconds(30); // compiling a policy can take longer than a decision
        });
        services.AddScoped<PolicyVersionService>();

        if (enableSync)
        {
            services.AddHostedService<PolicySyncService>();
        }

        services.AddHttpClient(OpaHealthCheck.ClientName, ConfigureClient);
        services.AddHealthChecks().AddCheck<OpaHealthCheck>(
            OpaPolicyEngine.ComponentName, HealthStatus.Unhealthy, ["guardrail"], TimeSpan.FromSeconds(5));

        return services;

        static void ConfigureClient(IServiceProvider sp, HttpClient client)
        {
            var options = sp.GetRequiredService<IOptions<OpaOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/", UriKind.Absolute);
            client.Timeout = options.RequestTimeout;
            if (!string.IsNullOrEmpty(options.Token))
            {
                // OPA runs with --authentication=token: only Aegis may read decisions or replace policies.
                client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", options.Token);
            }
        }
    }
}
