using System.Security.Claims;
using Aegis.Contracts.Gateway;
using Aegis.Contracts.Security;
using Aegis.Gateway.ProviderRouter;

namespace Aegis.Api.Authentication;

/// <summary>Builds the <see cref="GatewayCaller"/> for a request from normalized Aegis claims.</summary>
public sealed class CallerResolver(ITenantStore tenants) : IGatewayCallerResolver
{
    public async Task<(GatewayCaller? Caller, string? Error)> ResolveAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var principalType = user.Get(AegisClaims.PrincipalType);
        var subject = user.Get(AegisClaims.Subject);
        var slug = user.Get(AegisClaims.Tenant);
        if (principalType is null || subject is null)
        {
            return (null, "Unrecognized principal.");
        }

        if (slug is null)
        {
            return (null, $"Your account is not assigned to a tenant. Ask an administrator to add you to a Keycloak group "
                + $"under /tenants/, or send '{OidcOptions.TenantHeader}' if you belong to several.");
        }

        Guid tenantId;
        if (Guid.TryParse(user.Get(AegisClaims.TenantId), out var keyTenantId))
        {
            tenantId = keyTenantId; // API keys: tenant resolved and checked during authentication
        }
        else
        {
            var tenant = await tenants.FindBySlugAsync(slug, cancellationToken);
            if (tenant is null || !tenant.IsActive)
            {
                return (null, $"Tenant '{slug}' does not exist in Aegis or is inactive.");
            }

            tenantId = tenant.Id;
        }

        return (new GatewayCaller(
            tenantId,
            slug,
            principalType,
            subject,
            Guid.TryParse(user.Get(AegisClaims.ApiKeyId), out var keyId) ? keyId : null,
            user.GetAll(AegisClaims.Role),
            user.GetAll(AegisClaims.Permission)), null);
    }
}
