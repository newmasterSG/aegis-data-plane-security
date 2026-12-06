namespace Aegis.Contracts.Gateway;

/// <summary>How the caller authenticated.</summary>
public static class PrincipalTypes
{
    /// <summary>A service or agent using an Aegis API key.</summary>
    public const string ApiKey = "api_key";

    /// <summary>A person signed in through the identity provider (Keycloak / OIDC).</summary>
    public const string User = "user";
}

/// <summary>The authenticated client behind a gateway request.</summary>
/// <param name="PrincipalType">One of <see cref="PrincipalTypes"/>.</param>
/// <param name="Subject">Stable identity: the API key id, or the OIDC <c>sub</c>.</param>
/// <param name="ApiKeyId">Set for API-key callers only.</param>
/// <param name="Roles">Identity-provider roles (empty for API keys).</param>
/// <param name="Permissions">Effective permissions after RBAC expansion (see <c>Permissions</c>).</param>
public sealed record GatewayCaller(
    Guid TenantId,
    string TenantSlug,
    string PrincipalType,
    string Subject,
    Guid? ApiKeyId,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions);

/// <summary>Where a model alias is served: the provider key and the model name as that provider knows it.</summary>
public sealed record ModelRouteTarget(string Alias, string Provider, string ProviderModel);

/// <summary>What an API key resolves to. Only looked up by the SHA-256 hash of the presented key.</summary>
public sealed record ApiKeyIdentity(
    Guid ApiKeyId,
    Guid TenantId,
    string TenantSlug,
    bool TenantIsActive,
    IReadOnlyList<string> Scopes,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? RevokedAt);

public sealed record TenantInfo(Guid Id, string Slug, bool IsActive);

public interface IApiKeyStore
{
    Task<ApiKeyIdentity?> FindByHashAsync(byte[] keyHash, CancellationToken cancellationToken = default);
}

public interface ITenantStore
{
    Task<TenantInfo?> FindBySlugAsync(string slug, CancellationToken cancellationToken = default);
}

public interface IModelRouteStore
{
    /// <summary>
    /// Resolves <paramref name="alias"/> for a tenant: an enabled tenant-specific route wins over an enabled global
    /// one. Returns <c>null</c> when the alias is unknown or disabled.
    /// </summary>
    Task<ModelRouteTarget?> ResolveAsync(Guid tenantId, string alias, CancellationToken cancellationToken = default);
}
