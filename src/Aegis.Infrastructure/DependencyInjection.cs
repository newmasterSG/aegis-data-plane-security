using Aegis.Contracts.Audit;
using Aegis.Contracts.Gateway;
using Aegis.Contracts.Licensing;
using Aegis.Contracts.Policy;
using Aegis.Contracts.Security;
using Aegis.Infrastructure.Persistence;
using Aegis.Infrastructure.Persistence.Stores;
using Aegis.Infrastructure.SecurityEvents;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Aegis.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Aegis";

    /// <summary>
    /// Registers <see cref="AegisDbContext"/> against PostgreSQL (<c>ConnectionStrings:Aegis</c>), the EF-backed
    /// stores (tenants, API keys, model routes, policy versions, license, audit), the security event pipeline and a
    /// <c>postgres</c> health check. Keep the password out of appsettings: use user-secrets or environment variables.
    /// </summary>
    public static IServiceCollection AddAegisPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Connection string 'ConnectionStrings:{ConnectionStringName}' is not configured.");
        }

        services.TryAddSingleton(TimeProvider.System);

        // The factory (singleton) serves background writers; the scoped context serves request-bound work.
        services.AddDbContextFactory<AegisDbContext>(options => AegisDbContext.Configure(options, connectionString));

        services.AddScoped<IApiKeyStore, EfApiKeyStore>();
        services.AddScoped<ITenantStore, EfTenantStore>();
        services.AddScoped<IModelRouteStore, EfModelRouteStore>();
        services.AddScoped<IPolicyVersionStore, EfPolicyVersionStore>();
        services.AddScoped<ILicenseStore, EfLicenseStore>();
        services.AddSingleton<IAuditSink, EfAuditSink>();

        services.AddSingleton<ChannelSecurityEventSink>();
        services.AddSingleton<ISecurityEventSink>(sp => sp.GetRequiredService<ChannelSecurityEventSink>());
        services.AddHostedService<SecurityEventWriter>();

        services.AddHealthChecks()
            .AddDbContextCheck<AegisDbContext>("postgres", tags: ["ready", "db"]);

        return services;
    }
}
