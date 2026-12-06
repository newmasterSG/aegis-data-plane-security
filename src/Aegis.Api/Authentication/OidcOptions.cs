using System.ComponentModel.DataAnnotations;

namespace Aegis.Api.Authentication;

/// <summary>Sign-in for people through an OpenID Connect provider (Keycloak).</summary>
public sealed class OidcOptions
{
    public const string SectionName = "Aegis:Auth:Oidc";

    public bool Enabled { get; set; } = true;

    /// <summary>Issuer URL, e.g. <c>http://localhost:8080/realms/aegis</c>. Discovery and keys are fetched from it.</summary>
    [Required, Url]
    public string Authority { get; set; } = "http://localhost:8080/realms/aegis";

    /// <summary>Tokens must be issued for this audience (Keycloak audience mapper).</summary>
    [Required]
    public string Audience { get; set; } = "aegis-gateway";

    /// <summary>Only for local development against plain-HTTP Keycloak.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>Access-token claim holding the user's roles (a multivalued realm-role mapper).</summary>
    [Required]
    public string RolesClaim { get; set; } = "aegis_roles";

    /// <summary>Access-token claim holding full group paths (group membership mapper with full path).</summary>
    [Required]
    public string GroupsClaim { get; set; } = "groups";

    /// <summary>Group path prefix that assigns tenants: membership in <c>/tenants/acme</c> means tenant <c>acme</c>.</summary>
    [Required]
    public string TenantGroupPrefix { get; set; } = "/tenants/";

    /// <summary>Header that picks the tenant when a user belongs to several.</summary>
    public const string TenantHeader = "x-aegis-tenant";
}
