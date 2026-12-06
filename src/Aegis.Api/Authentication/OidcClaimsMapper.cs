using System.Security.Claims;
using Aegis.Contracts.Gateway;
using Aegis.Contracts.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace Aegis.Api.Authentication;

/// <summary>
/// Turns a validated Keycloak access token into normalized Aegis claims: subject and name, roles, permissions
/// (via <see cref="RbacOptions"/>), and the tenant (via <c>/tenants/{slug}</c> group membership).
/// </summary>
internal static class OidcClaimsMapper
{
    public static void Map(TokenValidatedContext context, OidcOptions oidc, RbacOptions rbac)
    {
        var principal = context.Principal!;
        var identity = (ClaimsIdentity)principal.Identity!;

        var subject = principal.FindFirst("sub")?.Value;
        if (string.IsNullOrEmpty(subject))
        {
            context.Fail("Token has no 'sub' claim.");
            return;
        }

        var name = principal.FindFirst("preferred_username")?.Value ?? subject;
        var roles = principal.FindAll(oidc.RolesClaim).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToList();

        var tenants = principal.FindAll(oidc.GroupsClaim)
            .Select(c => c.Value)
            .Where(g => g.StartsWith(oidc.TenantGroupPrefix, StringComparison.Ordinal))
            .Select(g => g[oidc.TenantGroupPrefix.Length..])
            .Where(slug => slug.Length > 0 && !slug.Contains('/'))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var requested = context.Request.Headers[OidcOptions.TenantHeader].ToString();
        var tenant = requested.Length > 0
            ? tenants.Contains(requested, StringComparer.Ordinal) ? requested : null
            : tenants.Count == 1 ? tenants[0] : null;

        if (requested.Length > 0 && tenant is null)
        {
            context.Fail($"User is not a member of tenant '{requested}'.");
            return;
        }

        identity.AddClaim(new Claim(AegisClaims.PrincipalType, PrincipalTypes.User));
        identity.AddClaim(new Claim(AegisClaims.Subject, subject));
        identity.AddClaim(new Claim(AegisClaims.Name, name));
        if (tenant is not null)
        {
            identity.AddClaim(new Claim(AegisClaims.Tenant, tenant));
        }

        identity.AddClaims(roles.Select(r => new Claim(AegisClaims.Role, r)));
        identity.AddClaims(rbac.PermissionsFor(roles).Select(p => new Claim(AegisClaims.Permission, p)));
    }
}
