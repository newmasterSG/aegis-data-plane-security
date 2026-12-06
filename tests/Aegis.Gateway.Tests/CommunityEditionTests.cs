using Aegis.Contracts.Editions;
using Aegis.Contracts.Licensing;

namespace Aegis.Gateway.Tests;

public sealed class CommunityEditionTests
{
    private readonly SeatStore _store = new();
    private readonly CommunityEdition _edition;

    public CommunityEditionTests() => _edition = new CommunityEdition(_store);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<string?> CreateKeyAsync(string who, bool primaryTenant = true) =>
        (await _edition.CheckApiKeyCreationAsync(who, primaryTenant, Ct))?.Code;

    [Theory]
    [InlineData("ollama")]
    [InlineData("OpenAI")] // provider keys are case-insensitive
    public void Community_providers_are_allowed(string provider) => Assert.Null(_edition.CheckProvider(provider));

    [Fact]
    public void Paid_features_are_refused_with_the_edition_that_has_them()
    {
        AssertRefused(_edition.CheckProvider("vllm"), "more_providers", "Aegis Professional");
        AssertRefused(_edition.CheckPeopleOnGateway(), "team_management", "Aegis Professional");
        AssertRefused(_edition.CheckPolicyAuthoring(), "advanced_policies", "Aegis Professional");
    }

    [Fact]
    public async Task Community_has_one_administrator()
    {
        Assert.Null(await CreateKeyAsync("user:alice"));
        Assert.Null(await CreateKeyAsync("user:alice"));
        Assert.Equal(EditionRefusal.NotLicensed, await CreateKeyAsync("user:bob"));
        Assert.Equal(EditionRefusal.NotLicensed, await CreateKeyAsync("api_key:made-by-alice"));
    }

    [Fact]
    public async Task Community_has_one_tenant_and_a_refused_request_does_not_take_the_seat()
    {
        AssertRefused(await _edition.CheckApiKeyCreationAsync("user:bob", isPrimaryTenant: false, Ct), "multi_tenant", "Aegis Enterprise");
        Assert.Null(_store.Administrator);
    }

    private static void AssertRefused(EditionRefusal? refusal, string feature, string edition)
    {
        Assert.NotNull(refusal);
        Assert.Equal(403, refusal.StatusCode);
        Assert.Equal(EditionRefusal.NotLicensed, refusal.Code);
        Assert.Equal($"'{feature}' requires {edition}.", refusal.Message);
    }

    /// <summary>Only the administrator seat: Community never reads or writes a license token.</summary>
    private sealed class SeatStore : ILicenseStore
    {
        public string? Administrator { get; private set; }

        public Task<StoredLicense> GetAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SaveTokenAsync(string? token, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<string> ClaimAdministratorAsync(string administrator, CancellationToken cancellationToken = default) =>
            Task.FromResult(Administrator ??= administrator);

        public Task ResetAdministratorAsync(CancellationToken cancellationToken = default)
        {
            Administrator = null;
            return Task.CompletedTask;
        }
    }
}
