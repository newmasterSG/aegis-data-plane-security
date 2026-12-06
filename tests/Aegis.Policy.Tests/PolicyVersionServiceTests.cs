using System.Net;
using System.Security.Cryptography;
using System.Text;
using Aegis.Contracts.Policy;
using Aegis.Contracts.Security;
using Aegis.Policy.PolicyEvaluator;
using Aegis.Policy.Versioning;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Aegis.Policy.Tests;

public sealed class PolicyVersionServiceTests
{
    private const string ValidPolicy = """
        package aegis.gateway

        default decision := {"action": "allow", "reasons": [], "redact": []}
        """;

    private readonly InMemoryPolicyStore _store = new();
    private readonly RecordingSink _events = new();
    private string? _opaModule; // what the fake OPA currently holds
    private string? _rejectWith; // compile error to return on PUT

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ActivePolicyTracker? _tracker;

    private ActivePolicyTracker Tracker => _tracker ??= new ActivePolicyTracker(
        new ServiceCollection().AddSingleton<IPolicyVersionStore>(_store).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
        TimeProvider.System);

    private (PolicyVersionService Service, FakeHttpMessageHandler Opa) Create()
    {
        var handler = new FakeHttpMessageHandler(request =>
        {
            Assert.EndsWith("/v1/policies/aegis-gateway", request.RequestUri!.AbsolutePath);
            if (request.Method == HttpMethod.Get)
            {
                return _opaModule is null
                    ? new HttpResponseMessage(HttpStatusCode.NotFound)
                    : FakeHttpMessageHandler.JsonResponse(
                        "{\"result\":{\"id\":\"aegis-gateway\",\"raw\":" + System.Text.Json.JsonSerializer.Serialize(_opaModule) + "}}");
            }

            if (_rejectWith is not null)
            {
                return FakeHttpMessageHandler.JsonResponse(
                    "{\"code\":\"invalid_parameter\",\"errors\":[{\"message\":\"" + _rejectWith + "\",\"location\":{\"row\":3}}]}",
                    HttpStatusCode.BadRequest);
            }

            _opaModule = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var admin = new OpaPolicyAdmin(new HttpClient(handler) { BaseAddress = new Uri("http://opa.test/") }, Options.Create(new OpaOptions()));
        return (new PolicyVersionService(_store, admin, _events, Tracker, TimeProvider.System, NullLogger<PolicyVersionService>.Instance), handler);
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("package something.else\nallow := true", "package aegis.gateway")]
    [InlineData("package aegis.gateway\npolicy_version := 99", "reserved")]
    public void Validate_rejects_unacceptable_policies(string rego, string expected)
    {
        Assert.Contains(expected, PolicyVersionService.Validate(rego));
    }

    [Fact]
    public void Compose_appends_the_version_rule_and_normalizes_line_endings()
    {
        var composed = PolicyVersionService.Compose("package aegis.gateway\r\nx := 1\r\n", 5);

        Assert.DoesNotContain("\r", composed);
        Assert.EndsWith("policy_version := 5\n", composed);
        Assert.Null(PolicyVersionService.Validate("package aegis.gateway\n# mentions policy_version := N in a comment"));
    }

    [Fact]
    public async Task Draft_then_activate_publishes_to_opa_and_records_who_did_it()
    {
        var (service, _) = Create();

        var (draft, error) = await service.CreateDraftAsync(ValidPolicy, "first", "user:alice", Ct);
        Assert.Null(error);
        Assert.Equal(1, draft!.Version);
        Assert.Null(_opaModule); // drafts are not enforced

        var result = await service.ActivateAsync(1, "user:alice", Ct);

        Assert.Equal(PolicyActivationStatus.Activated, result.Status);
        Assert.Equal(PolicyVersionService.Compose(ValidPolicy, 1), _opaModule);
        Assert.Equal(PolicyVersionStatus.Active, _store.Rows[1].Info.Status);
        Assert.Equal("user:alice", _store.Rows[1].Info.ActivatedBy);

        var activated = Assert.Single(_events.Events, e => e.EventType == SecurityEventTypes.PolicyVersionActivated);
        Assert.Equal(SecuritySeverity.High, activated.Severity);
        Assert.Equal("user:alice", activated.Subject);
    }

    [Fact]
    public async Task Rollback_reactivates_an_archived_version()
    {
        var (service, _) = Create();
        await service.CreateDraftAsync(ValidPolicy, null, "user:alice", Ct);
        await service.CreateDraftAsync(ValidPolicy + "\n# v2", null, "user:alice", Ct);
        await service.ActivateAsync(1, "user:alice", Ct);
        await service.ActivateAsync(2, "user:alice", Ct);

        var rollback = await service.ActivateAsync(1, "user:bob", Ct);

        Assert.Equal(PolicyActivationStatus.Activated, rollback.Status);
        Assert.Equal(PolicyVersionStatus.Active, _store.Rows[1].Info.Status);
        Assert.Equal(PolicyVersionStatus.Archived, _store.Rows[2].Info.Status);
        Assert.EndsWith("policy_version := 1\n", _opaModule);
    }

    [Fact]
    public async Task Compile_error_rejects_activation_and_keeps_the_previous_version()
    {
        var (service, _) = Create();
        await service.CreateDraftAsync(ValidPolicy, null, "user:alice", Ct);
        await service.ActivateAsync(1, "user:alice", Ct);
        await service.CreateDraftAsync("package aegis.gateway\n\ndecision := {", null, "user:alice", Ct);

        _rejectWith = "rego_parse_error: unexpected eof token";
        var result = await service.ActivateAsync(2, "user:alice", Ct);

        Assert.Equal(PolicyActivationStatus.Rejected, result.Status);
        Assert.Contains("line 3: rego_parse_error", result.Error);
        Assert.Equal(PolicyVersionStatus.Active, _store.Rows[1].Info.Status);
        Assert.Equal(PolicyVersionStatus.Draft, _store.Rows[2].Info.Status);
        Assert.EndsWith("policy_version := 1\n", _opaModule);
        Assert.Contains(_events.Events, e => e.EventType == SecurityEventTypes.PolicyActivationRejected);
    }

    [Fact]
    public async Task Sync_bootstraps_the_bundled_policy_as_version_1()
    {
        var (service, _) = Create();

        await service.EnsureSyncedAsync(Ct);

        var active = Assert.Single(_store.Rows.Values);
        Assert.Equal(PolicyVersionStatus.Active, active.Info.Status);
        Assert.Equal(PolicyVersionService.SystemActor, active.Info.CreatedBy);
        Assert.Contains("restricted_pii", active.Rego); // the real policies/aegis/gateway.rego, embedded
        Assert.EndsWith("policy_version := 1\n", _opaModule);
    }

    [Fact]
    public async Task Sync_repairs_drift_and_flags_tampering()
    {
        var (service, opa) = Create();
        await service.CreateDraftAsync(ValidPolicy, null, "user:alice", Ct);
        await service.ActivateAsync(1, "user:alice", Ct);
        _events.Events.Clear();

        // In sync: read only, no publish.
        var before = opa.Requests.Count;
        await service.EnsureSyncedAsync(Ct);
        Assert.Equal(before + 1, opa.Requests.Count);
        Assert.Empty(_events.Events);

        // OPA restarted (empty): routine repair.
        _opaModule = null;
        await service.EnsureSyncedAsync(Ct);
        Assert.Equal(SecuritySeverity.Info, Assert.Single(_events.Events).Severity);
        Assert.EndsWith("policy_version := 1\n", _opaModule);

        // Someone pushed a different policy straight into OPA: repaired and flagged.
        _events.Events.Clear();
        _opaModule = "package aegis.gateway\ndefault decision := {\"action\": \"allow\"}";
        await service.EnsureSyncedAsync(Ct);
        var tamper = Assert.Single(_events.Events);
        Assert.Equal(SecurityEventTypes.PolicyDriftRepaired, tamper.EventType);
        Assert.Equal(SecuritySeverity.High, tamper.Severity);
        Assert.Equal(PolicyVersionService.Compose(ValidPolicy, 1), _opaModule);
    }

    [Fact]
    public async Task Guard_accepts_only_the_active_version_and_requests_a_resync_otherwise()
    {
        var (service, _) = Create();
        await service.CreateDraftAsync(ValidPolicy, null, "user:alice", Ct);
        await service.CreateDraftAsync(ValidPolicy + "\n# v2", null, "user:alice", Ct);
        await service.ActivateAsync(2, "user:alice", Ct);

        Assert.True(await Tracker.ConfirmAsync(2, Ct));
        Assert.False(Tracker.SyncRequests.TryRead(out _));

        Assert.False(await Tracker.ConfirmAsync(1, Ct));    // stale or tampered
        Assert.False(await Tracker.ConfirmAsync(null, Ct)); // no policy_version at all
        Assert.True(Tracker.SyncRequests.TryRead(out _));
    }

    [Fact]
    public async Task Guard_refreshes_from_the_database_when_another_instance_activated_a_version()
    {
        var (service, _) = Create();
        await service.CreateDraftAsync(ValidPolicy, null, "user:alice", Ct);
        await service.ActivateAsync(1, "user:alice", Ct);

        // Another Aegis instance activates version 2 directly in the shared database.
        await _store.CreateDraftAsync(ValidPolicy + "\n# v2", null, "user:bob", Ct);
        await _store.MarkActiveAsync(2, "user:bob", Ct);

        Assert.True(await Tracker.ConfirmAsync(2, Ct));
        Assert.Equal(2, Tracker.Expected);
    }

    private sealed class RecordingSink : ISecurityEventSink
    {
        public List<SecurityEvent> Events { get; } = [];

        public void Publish(SecurityEvent securityEvent) => Events.Add(securityEvent);
    }

    private sealed class InMemoryPolicyStore : IPolicyVersionStore
    {
        public SortedDictionary<int, PolicyVersionDocument> Rows { get; } = [];

        public Task<IReadOnlyList<PolicyVersionInfo>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PolicyVersionInfo>>(Rows.Values.Select(r => r.Info).ToList());

        public Task<PolicyVersionDocument?> GetAsync(int version, CancellationToken cancellationToken = default) =>
            Task.FromResult(Rows.GetValueOrDefault(version));

        public Task<PolicyVersionDocument?> GetActiveAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Rows.Values.SingleOrDefault(r => r.Info.Status == PolicyVersionStatus.Active));

        public Task<PolicyVersionInfo> CreateDraftAsync(string rego, string? notes, string createdBy, CancellationToken cancellationToken = default)
        {
            var version = Rows.Count + 1;
            var info = new PolicyVersionInfo(Guid.CreateVersion7(), version, PolicyVersionStatus.Draft,
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rego))), notes, createdBy, DateTimeOffset.UtcNow, null, null);
            Rows[version] = new PolicyVersionDocument(info, rego);
            return Task.FromResult(info);
        }

        public Task<PolicyVersionInfo> MarkActiveAsync(int version, string activatedBy, CancellationToken cancellationToken = default)
        {
            foreach (var (key, row) in Rows.Where(r => r.Value.Info.Status == PolicyVersionStatus.Active).ToList())
            {
                Rows[key] = row with { Info = row.Info with { Status = PolicyVersionStatus.Archived } };
            }

            var target = Rows[version];
            var info = target.Info with { Status = PolicyVersionStatus.Active, ActivatedBy = activatedBy, ActivatedAt = DateTimeOffset.UtcNow };
            Rows[version] = target with { Info = info };
            return Task.FromResult(info);
        }
    }
}
