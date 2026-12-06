using Aegis.Contracts.Licensing;

namespace Aegis.Contracts.Editions;

/// <summary>
/// Aegis Community: free, without a license and without a request limit. It has every security function (inspection,
/// redaction, secret blocking, policy enforcement, audit, key revocation, policy activation and rollback), with one
/// administrator, one tenant, API keys as gateway callers, the community providers and the bundled policy.
/// </summary>
public sealed class CommunityEdition(ILicenseStore store) : IEdition
{
    /// <summary>Values of <c>model_routes.provider</c> that Community may use.</summary>
    public static IReadOnlySet<string> Providers { get; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ollama", "openai" };

    public static EditionRefusal PeopleOnGateway { get; } = Requires("team_management", "Aegis Professional");

    public static EditionRefusal MoreProviders { get; } = Requires("more_providers", "Aegis Professional");

    public static EditionRefusal PolicyAuthoring { get; } = Requires("advanced_policies", "Aegis Professional");

    public static EditionRefusal MultipleTenants { get; } = Requires("multi_tenant", "Aegis Enterprise");

    public EditionRefusal? CheckPeopleOnGateway() => PeopleOnGateway;

    public EditionRefusal? CheckProvider(string provider) => Providers.Contains(provider) ? null : MoreProviders;

    public EditionRefusal? CheckPolicyAuthoring() => PolicyAuthoring;

    public async Task<EditionRefusal?> CheckApiKeyCreationAsync(
        string administrator, bool isPrimaryTenant, CancellationToken cancellationToken = default) =>
        isPrimaryTenant
            ? await ClaimAdministratorSeatAsync(administrator, cancellationToken).ConfigureAwait(false)
            : MultipleTenants; // checked first: a refused request must not take the seat

    /// <summary>
    /// Community has one administrator: the first one to create an API key takes the seat. The API's
    /// <c>reset-administrator</c> command frees it.
    /// </summary>
    public async Task<EditionRefusal?> ClaimAdministratorSeatAsync(
        string administrator, CancellationToken cancellationToken = default)
    {
        var holder = await store.ClaimAdministratorAsync(administrator, cancellationToken).ConfigureAwait(false);
        return holder == administrator
            ? null
            : new EditionRefusal(403, EditionRefusal.NotLicensed,
                "Aegis Community has one administrator, and it is someone else. Multiple administrators require "
                + "Aegis Professional. To hand over the role, run the API with 'reset-administrator'.");
    }

    private static EditionRefusal Requires(string feature, string edition) =>
        new(403, EditionRefusal.NotLicensed, $"'{feature}' requires {edition}.");
}
