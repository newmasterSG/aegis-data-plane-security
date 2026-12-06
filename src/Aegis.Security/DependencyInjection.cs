using Aegis.Contracts.Security;
using Aegis.Security.Inspection;
using Aegis.Security.PiiDetection;
using Aegis.Security.PromptInjection;
using Aegis.Security.SecretsDetection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Aegis.Security;

public static class DependencyInjection
{
    /// <summary>
    /// Registers content inspection: the in-process secret and prompt injection detectors always, Presidio PII detection when
    /// <c>Aegis:Security:Presidio:Enabled</c> is true (the default), and <see cref="IContentInspector"/>.
    /// </summary>
    public static IServiceCollection AddAegisSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<SecretPatternDetector>();
        services.AddSingleton<IContentDetector>(sp => sp.GetRequiredService<SecretPatternDetector>());
        services.AddSingleton<PromptInjectionDetector>();
        services.AddSingleton<IContentDetector>(sp => sp.GetRequiredService<PromptInjectionDetector>());
        services.AddTransient<IContentInspector, ContentInspector>();

        var presidio = configuration.GetSection(PresidioOptions.SectionName);
        if (presidio.GetValue(nameof(PresidioOptions.Enabled), defaultValue: true))
        {
            services.AddOptions<PresidioOptions>()
                .Bind(presidio)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            services.AddHttpClient<PresidioPiiDetector>(ConfigureClient);
            services.AddTransient<IContentDetector>(sp => sp.GetRequiredService<PresidioPiiDetector>());

            // Presidio is required while enabled (fail closed), so its outage makes the gateway unhealthy.
            services.AddHttpClient(PresidioHealthCheck.ClientName, ConfigureClient);
            services.AddHealthChecks().AddCheck<PresidioHealthCheck>(
                PresidioPiiDetector.ComponentName, HealthStatus.Unhealthy, ["guardrail"], TimeSpan.FromSeconds(5));
        }

        return services;

        static void ConfigureClient(IServiceProvider sp, HttpClient client)
        {
            var options = sp.GetRequiredService<IOptions<PresidioOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/", UriKind.Absolute);
            client.Timeout = options.RequestTimeout;
        }
    }
}
