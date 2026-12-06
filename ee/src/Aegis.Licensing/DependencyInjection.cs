using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Aegis.Licensing;

public static class DependencyInjection
{
    /// <summary>
    /// Registers license verification (<see cref="ILicenseProvider"/>) and renewal (<c>Aegis:Licensing</c>). Needs an
    /// <see cref="Contracts.Licensing.ILicenseStore"/> and a security event sink.
    /// </summary>
    public static IServiceCollection AddAegisLicensing(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddOptions<LicenseOptions>()
            .Bind(configuration.GetSection(LicenseOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<LicenseOptions>, LicenseOptionsValidator>();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(_ => TrustedLicenseKeys.FromEmbedded());
        services.AddSingleton<LicenseValidator>();
        services.AddSingleton(sp => new LicenseProvider(
            sp.GetRequiredService<LicenseValidator>(),
            sp.GetRequiredService<TimeProvider>(),
            UseDevelopmentLicense(sp.GetRequiredService<IOptions<LicenseOptions>>().Value, environment)));
        services.AddSingleton<ILicenseProvider>(sp => sp.GetRequiredService<LicenseProvider>());

        services.AddHttpClient(nameof(LicenseServerClient), (sp, client) =>
            {
                var options = sp.GetRequiredService<IOptions<LicenseOptions>>().Value;
                if (options.IsOnline)
                {
                    client.BaseAddress = new Uri(options.ServerUrl!.TrimEnd('/') + "/", UriKind.Absolute);
                }

                client.Timeout = options.RequestTimeout;
                client.MaxResponseContentBufferSize = LicenseServerClient.MaxResponseBytes;
            })
            // No redirects: one could carry the license key to another host.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5), // the client lives as long as the process
            })
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        services.AddSingleton(sp => new LicenseServerClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(LicenseServerClient))));

        services.AddSingleton<LicenseSynchronizer>();
        services.AddHostedService<LicenseRefreshService>();
        services.AddHealthChecks().AddCheck<LicenseHealthCheck>("license", tags: ["license"]);

        return services;
    }

    private static bool UseDevelopmentLicense(LicenseOptions options, IHostEnvironment environment) =>
#if DEBUG
        options.DevelopmentLicense && !options.IsOnline && environment.IsDevelopment();
#else
        false;
#endif
}
