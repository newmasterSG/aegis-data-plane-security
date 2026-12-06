using System.Net;
using System.Text;
using System.Text.Json;
using Aegis.Contracts.Licensing;
using Aegis.Contracts.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Aegis.Licensing.Tests;

public sealed class LicenseSynchronizerTests : IDisposable
{
    private readonly TestSigner _signer = new();
    private readonly ManualTime _time = new(TestLicense.Now);
    private readonly InMemoryLicenseStore _store = new();
    private readonly RecordingSink _events = new();
    private readonly FakeServer _server;
    private readonly LicenseProvider _provider;
    private readonly LicenseOptions _options = new() { ServerUrl = "https://licenses.test", LicenseKey = "aegl_secret" };

    public LicenseSynchronizerTests()
    {
        _server = new FakeServer(_ => Token(_signer.Sign(TestLicense.Claims())));
        _provider = new LicenseProvider(new LicenseValidator(_signer.Trusted), _time);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _signer.Dispose();

    private LicenseSynchronizer Create()
    {
        var scopes = new ServiceCollection().AddSingleton<ILicenseStore>(_store).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var client = new LicenseServerClient(new HttpClient(_server) { BaseAddress = new Uri("https://licenses.test/") });
        return new LicenseSynchronizer(_provider, scopes, client, Options.Create(_options), _events, _time, NullLogger<LicenseSynchronizer>.Instance);
    }

    private static HttpResponseMessage Token(string token) => Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { token }));

    private static HttpResponseMessage Refuse(string code) =>
        Json(HttpStatusCode.Forbidden, JsonSerializer.Serialize(new { error = new { code, message = "no" } }));

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Without_a_license_aegis_is_community_and_that_is_not_an_alarm()
    {
        Assert.Equal(LicenseDecision.Unavailable, _provider.Check(LicenseFeature.AdvancedPolicies));

        _options.LicenseKey = null;
        await Create().SyncAsync(Ct);

        Assert.Equal(LicenseStatus.Missing, _provider.Current.Status);
        Assert.Equal(LicenseDecision.FeatureNotLicensed, _provider.Check(LicenseFeature.AdvancedPolicies));
        Assert.Empty(_server.Requests); // air-gapped: no calls out
        Assert.Equal(SecuritySeverity.Info, Assert.Single(_events.Events).Severity);
    }

    [Fact]
    public async Task License_key_is_exchanged_for_a_token_that_is_stored_and_enforced()
    {
        _server.Respond = _ => Token(_signer.Sign(TestLicense.Claims(LicenseFeature.AdvancedPolicies)));

        await Create().SyncAsync(Ct);

        Assert.Equal(LicenseDecision.Allowed, _provider.Check(LicenseFeature.AdvancedPolicies));
        Assert.Equal(LicenseDecision.FeatureNotLicensed, _provider.Check(LicenseFeature.MultiTenant));
        Assert.NotNull(_store.Token);

        var (path, body) = Assert.Single(_server.Requests);
        Assert.Equal("/v1/licenses/token", path);
        using var sent = JsonDocument.Parse(body);
        Assert.Equal(["license_key", "deployment_id"], sent.RootElement.EnumerateObject().Select(p => p.Name)); // and nothing else
    }

    [Fact]
    public async Task Renewal_waits_for_the_refresh_interval()
    {
        var sync = Create();
        await sync.SyncAsync(Ct);
        _time.Now += TimeSpan.FromMinutes(59);
        await sync.SyncAsync(Ct);
        Assert.Single(_server.Requests);

        _time.Now += TimeSpan.FromMinutes(1);
        await sync.SyncAsync(Ct);
        Assert.Equal(2, _server.Requests.Count);
    }

    public static TheoryData<string> Outages => ["throw", "timeout", "500", "429", "html", "403-html", "empty"];

    [Theory]
    [MemberData(nameof(Outages))]
    public async Task Server_outage_keeps_the_installed_license_and_retries(string outage)
    {
        _store.Token = _signer.Sign(TestLicense.Claims());
        _server.Respond = _ => outage switch
        {
            "throw" => throw new HttpRequestException("no route"),
            "timeout" => throw new TaskCanceledException("timeout"),
            "500" => Json(HttpStatusCode.InternalServerError, "{}"),
            "429" => Json(HttpStatusCode.TooManyRequests, ""),
            "html" => new(HttpStatusCode.OK) { Content = new StringContent("<html>login</html>", Encoding.UTF8, "text/html") },
            "403-html" => new(HttpStatusCode.Forbidden) { Content = new StringContent("<html>proxy</html>", Encoding.UTF8, "text/html") },
            _ => Json(HttpStatusCode.OK, "{}"),
        };

        var sync = Create();
        await sync.SyncAsync(Ct);

        Assert.Equal(LicenseStatus.Valid, _provider.Current.Status);
        Assert.Equal(0, _store.Saves);

        await sync.SyncAsync(Ct);
        Assert.Single(_server.Requests); // backs off
        _time.Now += _options.RetryInterval;
        await sync.SyncAsync(Ct);
        Assert.Equal(2, _server.Requests.Count);
    }

    [Fact]
    public async Task License_lapses_through_grace_while_the_server_is_unreachable()
    {
        var sync = Create();
        await sync.SyncAsync(Ct);
        _server.Respond = _ => throw new HttpRequestException("blocked by the firewall");

        _time.Now = TestLicense.Now.AddDays(15);
        Assert.Equal(LicenseStatus.Grace, _provider.Current.Status); // evaluated on read, without any sync
        Assert.Equal(LicenseDecision.Allowed, _provider.Check(LicenseFeature.AdvancedPolicies));
        await sync.SyncAsync(Ct);

        _time.Now = TestLicense.Now.AddDays(22);
        Assert.Equal("community", _provider.Current.Edition);
        Assert.Equal(LicenseDecision.FeatureNotLicensed, _provider.Check(LicenseFeature.AdvancedPolicies));
        await sync.SyncAsync(Ct);

        Assert.Equal(["valid", "grace", "expired"], _events.Events
            .Where(e => e.EventType == SecurityEventTypes.LicenseStatusChanged).Select(e => e.Details!["to"]));
    }

    [Fact]
    public async Task Revocation_takes_effect_at_the_next_renewal_and_survives_a_restart()
    {
        var sync = Create();
        await sync.SyncAsync(Ct);
        _server.Respond = _ => Refuse("license_revoked");
        _time.Now += _options.RefreshInterval;

        await sync.SyncAsync(Ct);

        Assert.Equal(LicenseDecision.FeatureNotLicensed, _provider.Check(LicenseFeature.AdvancedPolicies));
        Assert.Null(_store.Token);
        Assert.Equal(SecuritySeverity.High, _events.Events[^1].Severity); // losing a license is an alarm
    }

    [Theory]
    [InlineData("license_suspended")]
    [InlineData("license_expired")]
    [InlineData("deployment_limit_reached")]
    [InlineData("unknown_license_key")]
    public async Task Other_refusals_let_the_installed_token_run_out(string code)
    {
        _store.Token = _signer.Sign(TestLicense.Claims());
        _server.Respond = _ => Refuse(code);

        await Create().SyncAsync(Ct);

        Assert.Equal(LicenseStatus.Valid, _provider.Current.Status);
        Assert.NotNull(_store.Token);
    }

    [Fact]
    public async Task Impostor_server_cannot_install_or_replace_a_license()
    {
        using var impostor = new TestSigner();
        var genuine = _signer.Sign(TestLicense.Claims());
        _store.Token = genuine;
        _server.Respond = _ => Token(impostor.Sign(TestLicense.Claims()));

        await Create().SyncAsync(Ct);

        Assert.Equal(genuine, _store.Token);
        Assert.Equal(LicenseStatus.Valid, _provider.Current.Status);
    }

    [Fact]
    public async Task Token_edited_in_the_database_is_invalid()
    {
        _options.LicenseKey = null;
        _store.Token = _signer.Sign(TestLicense.Claims())[..^4] + "AAAA";

        await Create().SyncAsync(Ct);

        Assert.Equal(LicenseStatus.Invalid, _provider.Current.Status);
        Assert.Equal(LicenseDecision.FeatureNotLicensed, _provider.Check(LicenseFeature.AdvancedPolicies));
    }

    [Fact]
    public async Task Another_replicas_token_is_picked_up_from_the_database()
    {
        _options.LicenseKey = null;
        var sync = Create();
        await sync.SyncAsync(Ct);
        Assert.Equal(LicenseStatus.Missing, _provider.Current.Status);

        _store.Token = _signer.Sign(TestLicense.Claims());
        await sync.SyncAsync(Ct);
        Assert.Equal(LicenseStatus.Valid, _provider.Current.Status);
    }

    [Fact]
    public async Task Administrator_can_install_a_genuine_offline_license_only()
    {
        _options.LicenseKey = null;
        var sync = Create();

        Assert.NotNull(await sync.InstallAsync("garbage", "user:alice", Ct));
        Assert.Contains("different deployment", await sync.InstallAsync(
            _signer.Sign(TestLicense.Claims() with { DeploymentId = Guid.NewGuid() }), "user:alice", Ct));
        _time.Now = TestLicense.Now.AddDays(30);
        Assert.Contains("expired", await sync.InstallAsync(_signer.Sign(TestLicense.Claims()), "user:alice", Ct));
        Assert.Null(_store.Token);
        _time.Now = TestLicense.Now;

        Assert.Null(await sync.InstallAsync("  " + _signer.Sign(TestLicense.Claims()) + "\n", "user:alice", Ct));

        Assert.Equal(LicenseDecision.Allowed, _provider.Check(LicenseFeature.AdvancedPolicies));
        Assert.Equal("user:alice", Assert.Single(_events.Events, e => e.EventType == SecurityEventTypes.LicenseInstalled).Subject);
    }

    [Theory]
    [InlineData("http://licenses.example.com", false)]
    [InlineData("ftp://licenses.example.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("https://licenses.example.com", true)]
    [InlineData("http://localhost:5246", true)]
    public void License_key_is_only_sent_over_https_or_loopback(string? url, bool ok) =>
        Assert.Equal(ok, new LicenseOptionsValidator().Validate(null, new LicenseOptions { LicenseKey = "aegl_x", ServerUrl = url }).Succeeded);

    /// <summary>The development license must not exist outside Debug + Development, whatever is configured.</summary>
    [Theory]
    [InlineData("Development", null, true)]
    [InlineData("Production", null, false)]
    [InlineData("Staging", null, false)]
    [InlineData("Development", "aegl_x", false)]
    public async Task Development_license_needs_a_debug_build_and_the_development_environment(string environment, string? licenseKey, bool debugResult)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Aegis:Licensing:DevelopmentLicense"] = "true",
            ["Aegis:Licensing:LicenseKey"] = licenseKey,
            ["Aegis:Licensing:ServerUrl"] = "http://127.0.0.1:1", // refuses connections
        }).Build();
        var services = new ServiceCollection().AddLogging()
            .AddSingleton<ILicenseStore>(_store)
            .AddSingleton<ISecurityEventSink>(_events)
            .AddAegisLicensing(configuration, new TestEnvironment { EnvironmentName = environment })
            .BuildServiceProvider();

        await services.GetRequiredService<LicenseSynchronizer>().SyncAsync(Ct);

#if DEBUG
        var expected = debugResult;
#else
        _ = debugResult;
        var expected = false;
#endif
        Assert.Equal(expected, services.GetRequiredService<ILicenseProvider>().Check(LicenseFeature.AdvancedPolicies) == LicenseDecision.Allowed);
    }
}
