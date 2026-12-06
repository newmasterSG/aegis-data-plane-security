using System.Security.Claims;

namespace Aegis.Contracts.Security;

/// <summary>
/// The normalized claims every authenticated Aegis principal carries, whichever way it signed in
/// (API key or Keycloak). Downstream code reads only these, never scheme-specific claims.
/// </summary>
public static class AegisClaims
{
    public const string PrincipalType = "aegis:principal_type";
    public const string Subject = "aegis:subject";
    public const string Name = "aegis:name";
    public const string Tenant = "aegis:tenant";
    public const string TenantId = "aegis:tenant_id";
    public const string ApiKeyId = "aegis:api_key_id";
    public const string Role = "aegis:role";
    public const string Permission = "aegis:permission";

    public static string? Get(this ClaimsPrincipal user, string type) => user.FindFirst(type)?.Value;

    public static IReadOnlyList<string> GetAll(this ClaimsPrincipal user, string type) =>
        user.FindAll(type).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Human-readable actor for change records: <c>user:alice</c> or <c>api_key:&lt;id&gt;</c>.</summary>
    public static string Actor(this ClaimsPrincipal user) =>
        $"{user.Get(PrincipalType) ?? "unknown"}:{user.Get(Name) ?? user.Get(Subject) ?? "unknown"}";
}
