namespace Aegis.Contracts.Editions;

/// <summary>Why the edition in force refuses something, as an HTTP error.</summary>
/// <param name="StatusCode">403 when the edition does not include it; 503 when that is not known yet.</param>
public sealed record EditionRefusal(int StatusCode, string Code, string Message)
{
    /// <summary>The error code for something the edition in force does not include.</summary>
    public const string NotLicensed = "feature_not_licensed";
}

/// <summary>
/// What the edition in force allows beyond the security functions, which every edition has. This repository ships
/// <see cref="CommunityEdition"/>; the enterprise module (<c>ee/</c>) replaces it with an edition that reads the license.
/// </summary>
/// <remarks>
/// Asked only where something is used or created. A smaller edition stops growth but never locks anyone out, never
/// stops keys that already exist and never blocks a policy rollback.
/// </remarks>
public interface IEdition
{
    /// <summary>A person signed in through OIDC (Keycloak) calls the gateway. API keys always may.</summary>
    EditionRefusal? CheckPeopleOnGateway();

    /// <param name="provider">The route's <c>model_routes.provider</c>.</param>
    EditionRefusal? CheckProvider(string provider);

    /// <summary>Writing a new policy version. Activating an existing version is never refused.</summary>
    EditionRefusal? CheckPolicyAuthoring();

    /// <param name="administrator">Stable identity of the caller, e.g. <c>user:{sub}</c>.</param>
    /// <param name="isPrimaryTenant">Whether the key is for this deployment's first tenant.</param>
    Task<EditionRefusal?> CheckApiKeyCreationAsync(
        string administrator, bool isPrimaryTenant, CancellationToken cancellationToken = default);
}
