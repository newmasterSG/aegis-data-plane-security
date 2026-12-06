using Aegis.Contracts.Editions;

namespace Aegis.Licensing;

/// <summary>
/// The edition the license allows: each paid feature it includes lifts one <see cref="CommunityEdition"/> limit.
/// Without a usable license this is Community. Nothing Community allows waits for the license; anything beyond it is
/// refused with 503 until the license state has been loaded.
/// </summary>
public sealed class LicensedEdition(ILicenseProvider licenses, CommunityEdition community) : IEdition
{
    public EditionRefusal? CheckPeopleOnGateway() =>
        Unlock(community.CheckPeopleOnGateway(), LicenseFeature.TeamManagement);

    public EditionRefusal? CheckProvider(string provider) =>
        Unlock(community.CheckProvider(provider), LicenseFeature.MoreProviders);

    public EditionRefusal? CheckPolicyAuthoring() =>
        Unlock(community.CheckPolicyAuthoring(), LicenseFeature.AdvancedPolicies);

    /// <remarks>The administrator seat is a Community concept: with multiple administrators licensed, nobody takes it.</remarks>
    public async Task<EditionRefusal?> CheckApiKeyCreationAsync(
        string administrator, bool isPrimaryTenant, CancellationToken cancellationToken = default)
    {
        if (!isPrimaryTenant && Refusal(LicenseFeature.MultiTenant) is { } tenantRefusal)
        {
            return tenantRefusal;
        }

        return licenses.Check(LicenseFeature.MultipleAdministrators) switch
        {
            LicenseDecision.Allowed => null,
            LicenseDecision.Unavailable => LicenseRefusal.Unavailable, // do not hand out the seat on a guess
            _ => await community.ClaimAdministratorSeatAsync(administrator, cancellationToken).ConfigureAwait(false),
        };
    }

    /// <summary>What Community allows passes; what it refuses passes only if the license includes <paramref name="feature"/>.</summary>
    private EditionRefusal? Unlock(EditionRefusal? communityRefusal, string feature) =>
        communityRefusal is null ? null : Refusal(feature);

    private EditionRefusal? Refusal(string feature) => LicenseRefusal.For(licenses.Check(feature), feature);
}
