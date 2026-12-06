using Aegis.Contracts.Editions;
using Aegis.Contracts.Licensing;

namespace Aegis.Licensing.Tests;

public sealed class EditionTests : IDisposable
{
    private readonly TestSigner _signer = new();
    private readonly InMemoryLicenseStore _store = new();
    private readonly LicenseProvider _provider;
    private readonly LicensedEdition _edition;

    public EditionTests()
    {
        _provider = new LicenseProvider(new LicenseValidator(_signer.Trusted), new ManualTime(TestLicense.Now));
        _edition = new LicensedEdition(_provider, new CommunityEdition(_store));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _signer.Dispose();

    private void Use(IEnumerable<string>? features) =>
        _provider.Apply(new StoredLicense(TestLicense.Deployment, features is null ? null : _signer.Sign(TestLicense.Claims([.. features]))));

    private async Task<string?> CreateKeyAsync(string who, bool primaryTenant = true) =>
        (await _edition.CheckApiKeyCreationAsync(who, primaryTenant, Ct))?.Code;

    [Fact]
    public void Community_needs_no_license_and_has_no_paid_feature()
    {
        Use(null);
        Assert.Equal("community", _provider.Current.Edition);
        Assert.All(LicenseFeature.All, f => Assert.Equal(LicenseDecision.FeatureNotLicensed, _provider.Check(f)));
    }

    [Fact]
    public void Enterprise_includes_professional_and_more()
    {
        Assert.True(LicenseFeature.Enterprise.IsProperSupersetOf(LicenseFeature.Professional));
        Assert.Contains("Professional", LicenseRefusal.For(LicenseDecision.FeatureNotLicensed, LicenseFeature.MoreProviders)!.Message);
        Assert.Contains("Enterprise", LicenseRefusal.For(LicenseDecision.FeatureNotLicensed, LicenseFeature.MultiTenant)!.Message);
    }

    /// <summary>Core names the features and editions in its own refusals; they must match what licenses say.</summary>
    [Fact]
    public void Community_refusals_match_the_license_features()
    {
        Assert.Equal(CommunityEdition.PeopleOnGateway, NotLicensed(LicenseFeature.TeamManagement));
        Assert.Equal(CommunityEdition.MoreProviders, NotLicensed(LicenseFeature.MoreProviders));
        Assert.Equal(CommunityEdition.PolicyAuthoring, NotLicensed(LicenseFeature.AdvancedPolicies));
        Assert.Equal(CommunityEdition.MultipleTenants, NotLicensed(LicenseFeature.MultiTenant));

        static EditionRefusal? NotLicensed(string feature) => LicenseRefusal.For(LicenseDecision.FeatureNotLicensed, feature);
    }

    [Fact]
    public void Without_a_license_the_edition_is_community()
    {
        Use(null);
        Assert.Null(_edition.CheckProvider("ollama"));
        Assert.Equal(EditionRefusal.NotLicensed, _edition.CheckProvider("vllm")?.Code);
        Assert.Equal(EditionRefusal.NotLicensed, _edition.CheckPeopleOnGateway()?.Code);
        Assert.Equal(EditionRefusal.NotLicensed, _edition.CheckPolicyAuthoring()?.Code);
    }

    [Fact]
    public void Licensed_features_lift_the_community_limits()
    {
        Use([LicenseFeature.MoreProviders, LicenseFeature.TeamManagement, LicenseFeature.AdvancedPolicies]);
        Assert.Null(_edition.CheckProvider("vllm"));
        Assert.Null(_edition.CheckPeopleOnGateway());
        Assert.Null(_edition.CheckPolicyAuthoring());
    }

    [Fact]
    public async Task Community_has_one_administrator()
    {
        Use(null);
        Assert.Null(await CreateKeyAsync("user:alice"));
        Assert.Null(await CreateKeyAsync("user:alice"));
        Assert.Equal("feature_not_licensed", await CreateKeyAsync("user:bob"));
        Assert.Equal("feature_not_licensed", await CreateKeyAsync("api_key:made-by-alice"));
    }

    [Fact]
    public async Task Professional_has_many_administrators_but_one_tenant()
    {
        Use(LicenseFeature.Professional);
        Assert.Null(await CreateKeyAsync("user:alice"));
        Assert.Null(await CreateKeyAsync("user:bob"));
        Assert.Null(_store.Administrator); // the seat is a Community concept
        Assert.Equal("feature_not_licensed", await CreateKeyAsync("user:alice", primaryTenant: false));
    }

    [Fact]
    public async Task Enterprise_has_many_tenants()
    {
        Use(LicenseFeature.Enterprise);
        Assert.Null(await CreateKeyAsync("user:alice", primaryTenant: false));
    }

    [Fact]
    public async Task Refused_request_does_not_take_the_administrator_seat()
    {
        Use(null);
        Assert.NotNull(await CreateKeyAsync("user:bob", primaryTenant: false));
        Assert.Null(_store.Administrator);
    }

    [Fact]
    public async Task Nothing_is_decided_before_the_license_is_loaded()
    {
        Assert.Equal("license_unavailable", await CreateKeyAsync("user:alice"));
        Assert.Null(_store.Administrator);
        Assert.Equal("license_unavailable", _edition.CheckProvider("vllm")?.Code);
        Assert.Equal("license_unavailable", _edition.CheckPeopleOnGateway()?.Code);
        Assert.Equal("license_unavailable", _edition.CheckPolicyAuthoring()?.Code);
    }

    [Fact]
    public void What_community_allows_does_not_wait_for_the_license() =>
        Assert.Null(_edition.CheckProvider("ollama"));
}
