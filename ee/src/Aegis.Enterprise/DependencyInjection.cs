using Aegis.Contracts.Editions;
using Aegis.Enterprise.Endpoints;
using Aegis.Licensing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Aegis.Enterprise;

/// <summary>
/// The enterprise module: everything in <c>ee/</c> that the Aegis API host loads. The host calls it only when it was
/// built with the module (<c>AEGIS_EE</c>).
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registers license verification and renewal (<c>Aegis:Licensing</c>) and makes the license decide the edition
    /// in force, in place of <see cref="CommunityEdition"/>. Needs persistence and a security event sink.
    /// </summary>
    public static IServiceCollection AddAegisEnterprise(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddAegisLicensing(configuration, environment);

        services.TryAddScoped<CommunityEdition>();
        services.Replace(ServiceDescriptor.Scoped<IEdition, LicensedEdition>());

        return services;
    }

    /// <summary>Maps the enterprise admin endpoints: <c>GET/PUT /v1/admin/license</c>.</summary>
    public static IEndpointRouteBuilder MapAegisEnterprise(this IEndpointRouteBuilder app)
    {
        app.MapLicenseEndpoints();
        return app;
    }
}
