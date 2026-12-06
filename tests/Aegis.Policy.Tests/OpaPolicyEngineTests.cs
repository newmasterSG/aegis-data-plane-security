using System.Net;
using System.Text.Json;
using Aegis.Contracts.Gateway;
using Aegis.Contracts.Policy;
using Aegis.Contracts.Security;
using Aegis.Policy.PolicyEvaluator;
using Aegis.Policy.Versioning;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Aegis.Policy.Tests;

public sealed class OpaPolicyEngineTests
{
    private static readonly GatewayCaller Caller = new(
        Guid.Parse("0197c1d2-0000-7000-8000-000000000001"), "dev", PrincipalTypes.User, "user-sub-1", null,
        ["aegis-user"], ["chat:invoke"]);

    private static readonly ModelRouteTarget Route = new("chat-default", "ollama", "llama3.2:1b");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class StaticGuard(params int?[] accepted) : IPolicyVersionGuard
    {
        public Task<bool> ConfirmAsync(int? opaVersion, CancellationToken cancellationToken) =>
            Task.FromResult(accepted.Length == 0 || accepted.Contains(opaVersion));
    }

    private static OpaPolicyEngine Create(FakeHttpMessageHandler handler, IPolicyVersionGuard? guard = null) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://opa.test/") },
            Options.Create(new OpaOptions()),
            guard ?? new StaticGuard(),
            NullLogger<OpaPolicyEngine>.Instance);

    private static PolicyInput Input(PolicyDirection direction = PolicyDirection.Request) =>
        new(direction, Caller, Route, [new FindingSummary("EMAIL_ADDRESS", "pii", 2, 1.0)]);

    [Fact]
    public async Task Sends_metadata_only_input_and_maps_redact_decision()
    {
        var handler = FakeHttpMessageHandler.Json("""
            {"result":{"policy_version":4,"restricted_pii":["CREDIT_CARD"],
                       "decision":{"action":"redact","reasons":["PII pseudonymized: EMAIL_ADDRESS"],"redact":["EMAIL_ADDRESS"]}}}
            """);

        var decision = await Create(handler).EvaluateAsync(Input(), Ct);

        Assert.Equal(PolicyAction.Redact, decision.Action);
        Assert.Equal(["EMAIL_ADDRESS"], decision.RedactTypes);
        Assert.Equal(["PII pseudonymized: EMAIL_ADDRESS"], decision.Reasons);
        Assert.Equal(4, decision.PolicyVersion);

        Assert.Equal("http://opa.test/v1/data/aegis/gateway", handler.LastRequest.Uri.ToString());
        using var body = JsonDocument.Parse(handler.LastRequest.Body!);
        var input = body.RootElement.GetProperty("input");
        Assert.Equal("request", input.GetProperty("direction").GetString());
        Assert.Equal("dev", input.GetProperty("caller").GetProperty("tenant").GetString());
        var caller = input.GetProperty("caller");
        Assert.Equal("user", caller.GetProperty("principal_type").GetString());
        Assert.Equal("user-sub-1", caller.GetProperty("subject").GetString());
        Assert.Equal(JsonValueKind.Null, caller.GetProperty("api_key_id").ValueKind);
        Assert.Equal("aegis-user", caller.GetProperty("roles")[0].GetString());
        Assert.Equal("chat:invoke", caller.GetProperty("permissions")[0].GetString());
        Assert.Equal("llama3.2:1b", input.GetProperty("route").GetProperty("provider_model").GetString());
        var finding = input.GetProperty("findings")[0];
        Assert.Equal("EMAIL_ADDRESS", finding.GetProperty("type").GetString());
        Assert.Equal(2, finding.GetProperty("count").GetInt32());
        Assert.Equal(1.0, finding.GetProperty("max_score").GetDouble());
    }

    [Theory]
    [InlineData("allow", PolicyAction.Allow)]
    [InlineData("block", PolicyAction.Block)]
    public async Task Maps_allow_and_block(string action, PolicyAction expected)
    {
        var handler = FakeHttpMessageHandler.Json("{\"result\":{\"decision\":{\"action\":\"" + action + "\",\"reasons\":[],\"redact\":[]}}}");

        var decision = await Create(handler).EvaluateAsync(Input(PolicyDirection.Response), Ct);

        Assert.Equal(expected, decision.Action);
        using var body = JsonDocument.Parse(handler.LastRequest.Body!);
        Assert.Equal("response", body.RootElement.GetProperty("input").GetProperty("direction").GetString());
    }

    [Theory]
    [InlineData("{}")] // rule undefined: policy not loaded
    [InlineData("""{"result":{"policy_version":1}}""")] // package loaded but no decision rule
    [InlineData("""{"result":{"decision":{"action":"maybe"}}}""")]
    [InlineData("not json")]
    public async Task Missing_or_unknown_decisions_fail_closed(string response)
    {
        var handler = FakeHttpMessageHandler.Json(response);

        var ex = await Assert.ThrowsAsync<GuardrailUnavailableException>(() => Create(handler).EvaluateAsync(Input(), Ct));
        Assert.Equal("opa", ex.Component);
    }

    [Fact]
    public async Task Error_status_and_unreachable_opa_fail_closed()
    {
        await Assert.ThrowsAsync<GuardrailUnavailableException>(() =>
            Create(FakeHttpMessageHandler.Json("""{"code":"internal_error"}""", HttpStatusCode.InternalServerError)).EvaluateAsync(Input(), Ct));

        await Assert.ThrowsAsync<GuardrailUnavailableException>(() =>
            Create(FakeHttpMessageHandler.Throws(new HttpRequestException("refused"))).EvaluateAsync(Input(), Ct));
    }

    [Fact]
    public async Task Decision_from_an_unapproved_policy_version_fails_closed()
    {
        var handler = FakeHttpMessageHandler.Json(
            """{"result":{"policy_version":999,"decision":{"action":"allow","reasons":[],"redact":[]}}}""");

        var ex = await Assert.ThrowsAsync<GuardrailUnavailableException>(() =>
            Create(handler, new StaticGuard(3)).EvaluateAsync(Input(), Ct));

        Assert.Contains("999", ex.Message);
    }
}
