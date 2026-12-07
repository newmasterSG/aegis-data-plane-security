using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Audit;
using Aegis.Contracts.Editions;
using Aegis.Contracts.Gateway;
using Aegis.Contracts.Policy;
using Aegis.Contracts.Security;
using Aegis.Gateway.ProviderRouter;
using Aegis.Gateway.Streaming;
using Aegis.Providers.Bedrock;
using Aegis.Security.Inspection;
using Aegis.Security.SecretsDetection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Aegis.Gateway.Tests;

/// <summary>The whole data plane over real sockets: client → guard → YARP → provider, and back.</summary>
public sealed class ForwardingTests : IAsyncLifetime
{
    private const string Prompt = """{"model":"chat-default","messages":[{"role":"user","content":"Hello"}]}""";
    private const string Secret = "ghp_aBcDeFgHiJkLmNoPqRsTuVwXyZ0123456789";

    private const string BedrockModel = "arn:aws:bedrock:eu-central-1:123456789012:inference-profile/eu.anthropic.claude-sonnet-4-5-20250929-v1:0";
    private static readonly AwsCredentials BedrockCredentials = new("AKIDTEST", "test-secret", "test-session");

    private readonly Upstream _ollama = new("ollama");
    private readonly Upstream _vllm = new("vllm");
    private readonly Upstream _bedrock = new("bedrock", converse: true);
    private readonly FakeRouteStore _routes = new();
    private readonly FakePiiDetector _pii = new();
    private readonly FakeAuditSink _audit = new();
    private readonly FakeSecurityEventSink _securityEvents = new();
    private readonly FakeCallerResolver _callers = new();
    private readonly FakeEdition _fakeEdition = new();
    private IEdition? _edition; // the gateway's edition; _fakeEdition unless a test sets it before the first request
    private TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private TimeSpan _keepAliveDelay = new StreamKeepAliveOptions().Delay; // the production default unless a test sets it
    private AwsCredentialSource _bedrockCredentials = _ => ValueTask.FromResult(BedrockCredentials);
    private WebApplication? _gateway;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _ollama.StartAsync();
        await _vllm.StartAsync();
        await _bedrock.StartAsync();
        _routes.Routes["chat-default"] = new ModelRouteTarget("chat-default", "ollama", "llama3.2:1b");
        _routes.Routes["big"] = new ModelRouteTarget("big", "VLLM", "qwen"); // provider keys are case-insensitive
        _routes.Routes["claude"] = new ModelRouteTarget("claude", "bedrock", BedrockModel);
    }

    public async ValueTask DisposeAsync()
    {
        if (_gateway is not null)
        {
            await _gateway.DisposeAsync();
        }

        await _ollama.DisposeAsync();
        await _vllm.DisposeAsync();
        await _bedrock.DisposeAsync();
    }

    [Theory]
    [InlineData("chat-default", "ollama", "llama3.2:1b")]
    [InlineData("big", "vllm", "qwen")]
    public async Task Request_goes_only_to_the_provider_its_route_names(string alias, string provider, string providerModel)
    {
        var response = await PostAsync($$"""{"model":"{{alias}}","messages":[{"role":"user","content":"Hello"}]}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(alias, body.RootElement.GetProperty("model").GetString());
        Assert.Equal($"hi from {provider}", Content(body));

        var (hit, idle) = provider == "ollama" ? (_ollama, _vllm) : (_vllm, _ollama);
        Assert.Empty(idle.Requests);
        Assert.Empty(_bedrock.Requests);
        using var sent = JsonDocument.Parse(Assert.Single(hit.Requests).Body);
        Assert.Equal(providerModel, sent.RootElement.GetProperty("model").GetString());
    }

    [Fact]
    public async Task Bedrock_gets_a_converse_request_signed_exactly_as_it_arrives()
    {
        var response = await PostAsync("""
            {"model":"claude","temperature":0.3,"messages":[{"role":"system","content":"Be brief."},{"role":"user","content":"Mail alice@acme.com"}]}
            """);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var answer = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("claude", answer.RootElement.GetProperty("model").GetString());
        Assert.Equal("hi from bedrock", Content(answer));
        Assert.Equal(7, answer.RootElement.GetProperty("usage").GetProperty("total_tokens").GetInt32());
        Assert.Empty(_ollama.Requests);

        var sent = Assert.Single(_bedrock.Requests);
        Assert.Equal("/model/" + Uri.EscapeDataString(BedrockModel) + "/converse", sent.RawTarget);
        Assert.Equal(
            ["Accept", "Authorization", "Content-Length", "Content-Type", "Host", "x-amz-date", "x-amz-security-token"],
            sent.Headers.Keys.Order(StringComparer.Ordinal));

        using var body = JsonDocument.Parse(sent.Body);
        Assert.Equal("Be brief.", body.RootElement.GetProperty("system")[0].GetProperty("text").GetString());
        Assert.Equal(0.3, body.RootElement.GetProperty("inferenceConfig").GetProperty("temperature").GetDouble());
        Assert.DoesNotContain("alice@acme.com", sent.Body); // pseudonymized before it left

        // Re-sign what the provider received, with the same clock: a match proves that nothing between the signer and
        // the socket (YARP, HttpClient) changed the path, host, content type or body after signing.
        using var received = new HttpRequestMessage(HttpMethod.Post, $"http://{sent.Headers["Host"]}{sent.RawTarget}")
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(sent.Body)),
        };
        received.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(sent.Headers["Content-Type"]);
        var signedAt = DateTimeOffset.ParseExact(sent.Headers["X-Amz-Date"], "yyyyMMdd'T'HHmmss'Z'",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal);
        AwsSigV4.Sign(received, Encoding.UTF8.GetBytes(sent.Body), BedrockCredentials, "eu-central-1", "bedrock", signedAt);

        Assert.Equal(received.Headers.Authorization!.ToString(), sent.Headers["Authorization"]);
        Assert.Contains("/eu-central-1/bedrock/aws4_request", sent.Headers["Authorization"]);
    }

    [Fact]
    public async Task Bedrock_without_aws_credentials_is_502_and_nothing_is_sent()
    {
        _bedrockCredentials = _ => throw new InvalidOperationException("Unable to find credentials");

        var response = await PostAsync(Prompt.Replace("chat-default", "claude"));

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.DoesNotContain("credentials", await response.Content.ReadAsStringAsync(Ct));
        AssertNothingForwarded();
    }

    [Fact]
    public async Task Secret_in_a_bedrock_answer_never_reaches_the_caller()
    {
        _bedrock.Answer = _ => "token " + Secret;

        var response = await PostAsync(Prompt.Replace("chat-default", "claude"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(Secret, await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Provider_base_path_is_kept_and_its_own_credential_is_used()
    {
        await PostAsync(Prompt.Replace("chat-default", "big"));
        await PostAsync(Prompt);

        var vllm = Assert.Single(_vllm.Requests);
        Assert.Equal("/llm/v1/chat/completions", vllm.PathAndQuery);
        Assert.Equal("Bearer vllm-key", vllm.Headers["Authorization"]);
        Assert.False(Assert.Single(_ollama.Requests).Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task Nothing_of_the_client_request_but_vetted_content_reaches_the_provider()
    {
        // Tracing on, as in production: otherwise there is no activity and nothing to propagate.
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Microsoft.AspNetCore" or "System.Net.Http",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        var client = await ClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/V1/chat/completions?leak={Secret}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "aeg_callers_key");
        request.Headers.Add("Cookie", $"session={Secret}");
        request.Headers.Add("x-api-key", "aeg_callers_key");
        request.Headers.Add("x-aegis-tenant", "dev");
        request.Headers.Add("traceparent", "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01");
        request.Headers.Add("tracestate", $"x={Secret}");
        request.Headers.Add("baggage", $"x={Secret}");
        request.Content = Json($$"""{"model":"chat-default","user":"{{Secret}}","messages":[{"role":"user","content":"Hello","name":"{{Secret}}"}]}""");

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = Assert.Single(_ollama.Requests);
        Assert.Equal("/v1/chat/completions", sent.PathAndQuery);
        Assert.Equal(["Accept", "Content-Length", "Content-Type", "Host"], sent.Headers.Keys.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(Secret, sent.Body);
    }

    [Fact]
    public async Task Chunked_client_body_is_replaced_by_the_vetted_one()
    {
        var client = await ClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions") { Content = Json(Prompt) };
        request.Headers.TransferEncodingChunked = true;

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = Assert.Single(_ollama.Requests);
        Assert.Equal(Encoding.UTF8.GetByteCount(sent.Body).ToString(), sent.Headers["Content-Length"]);
    }

    [Fact]
    public async Task Secret_in_the_prompt_is_blocked_before_any_forwarding()
    {
        var response = await PostAsync(Prompt.Replace("Hello", "use " + Secret));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("aegis_policy_blocked", await response.Content.ReadAsStringAsync(Ct));
        AssertNothingForwarded();
    }

    [Fact]
    public async Task Guardrail_outage_is_503_and_nothing_is_forwarded()
    {
        _pii.Down = true;

        var response = await PostAsync(Prompt);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertNothingForwarded();
    }

    [Fact]
    public async Task Unauthenticated_request_is_401_and_nothing_is_forwarded()
    {
        var client = await ClientAsync();
        client.DefaultRequestHeaders.Authorization = null;

        var response = await client.PostAsync("/v1/chat/completions", Json(Prompt), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertNothingForwarded();
    }

    [Fact]
    public async Task Caller_without_a_tenant_and_invalid_json_are_rejected_before_forwarding()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync("{not json")).StatusCode);
        _callers.Caller = null;
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(Prompt)).StatusCode);
        AssertNothingForwarded();
    }

    /// <summary>
    /// Images and other content parts are not inspected, so they must not get through (OWASP LLM01 scenario 7). If
    /// multi-part content is ever supported, images need inspecting (OCR) or blocking first.
    /// </summary>
    [Fact]
    public async Task Image_content_parts_are_rejected_before_forwarding()
    {
        const string multimodal = """
            {"model":"chat-default","messages":[{"role":"user","content":[
              {"type":"text","text":"Describe this picture."},
              {"type":"image_url","image_url":{"url":"data:image/png;base64,iVBORw0KGgo="}}]}]}
            """;

        var response = await PostAsync(multimodal);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertNothingForwarded();
    }

    [Theory]
    [InlineData("azure-openai")]
    [InlineData(ProviderClusters.UnroutedCluster)]
    public async Task Route_to_an_unknown_provider_is_503(string provider)
    {
        _routes.Routes["odd"] = new ModelRouteTarget("odd", provider, "m");

        var response = await PostAsync(Prompt.Replace("chat-default", "odd"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("provider_unavailable", await response.Content.ReadAsStringAsync(Ct));
        AssertNothingForwarded();
    }

    [Fact]
    public async Task Provider_sees_pseudonyms_and_the_caller_gets_real_values()
    {
        _ollama.Answer = sent => sent.Contains("EMAIL_ADDRESS_1") && !sent.Contains("alice") ? "Mailed <EMAIL_ADDRESS_1>" : "no placeholder";

        var response = await PostAsync(Prompt.Replace("Hello", "Mail alice@acme.com"));

        Assert.DoesNotContain("alice@acme.com", Assert.Single(_ollama.Requests).Body);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("Mailed alice@acme.com", Content(body));
        Assert.Equal("redact", response.Headers.GetValues("x-aegis-request-action").Single());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Secret_in_the_answer_never_reaches_the_caller(bool stream)
    {
        _ollama.Answer = _ => "token " + Secret;

        var response = await PostAsync(stream ? Prompt.Replace("{\"model\"", "{\"stream\":true,\"model\"") : Prompt);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(Secret, await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Provider_headers_and_reason_phrase_do_not_reach_the_caller()
    {
        _ollama.BeforeAnswer = http =>
        {
            http.Response.Headers["x-leak"] = Secret;
            http.Response.Headers.SetCookie = "a=b";
            http.Features.Get<IHttpResponseFeature>()!.ReasonPhrase = Secret;
            return Task.CompletedTask;
        };

        var response = await PostAsync(Prompt);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("OK", response.ReasonPhrase);
        Assert.False(response.Headers.Contains("x-leak"));
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.True(response.Headers.Contains("x-aegis-request-id"));
    }

    [Fact]
    public async Task Streaming_clients_get_the_vetted_answer_as_sse()
    {
        var response = await PostAsync(Prompt.Replace("{\"model\"", "{\"stream\":true,\"model\""));

        Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.MediaType);
        var sse = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("hi from ollama", sse);
        Assert.EndsWith("data: [DONE]\n\n", sse);
        Assert.DoesNotContain("aegis-inspecting", sse); // a fast answer needs no keep-alive
    }

    [Fact]
    public async Task Slow_streaming_answer_keeps_the_connection_alive_with_comments_only()
    {
        _keepAliveDelay = TimeSpan.Zero;
        var release = new TaskCompletionSource();
        _bedrock.BeforeAnswer = _ => release.Task;
        var client = await ClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions") { Content = Json(StreamPrompt("claude")) };

        // Headers and comments arrive while the provider has not answered at all.
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.MediaType);
        Assert.True(response.Headers.Contains("x-aegis-request-id"));
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        Assert.Equal(": aegis-inspecting", await reader.ReadLineAsync(Ct));
        Assert.Equal("", await reader.ReadLineAsync(Ct));

        release.SetResult();
        var rest = await reader.ReadToEndAsync(Ct);

        var events = rest.Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.All(events, e => Assert.True(e.StartsWith(": aegis-inspecting") || e.StartsWith("data: "), e));
        Assert.Contains("hi from bedrock", rest);
        Assert.EndsWith("data: [DONE]\n\n", rest);
        Assert.Equal(AuditOutcome.Allowed, Assert.Single(_audit.Records).Outcome);
    }

    [Fact]
    public async Task Answer_blocked_after_the_keep_alive_started_is_an_error_event_without_the_text()
    {
        _keepAliveDelay = TimeSpan.Zero;
        _ollama.BeforeAnswer = _ => Task.Delay(200);
        _ollama.Answer = _ => "token " + Secret;

        var response = await PostAsync(StreamPrompt("chat-default"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode); // committed before the verdict
        var sse = await response.Content.ReadAsStringAsync(Ct);
        Assert.StartsWith(": aegis-inspecting\n\n", sse);
        Assert.Contains("\"code\":\"aegis_response_blocked\"", sse);
        Assert.DoesNotContain(Secret, sse);
        Assert.DoesNotContain("token", sse);
        Assert.DoesNotContain("[DONE]", sse); // an incomplete stream, as OpenAI SDKs expect for errors
        Assert.False(response.Headers.Contains("x-aegis-response-action"));
        var audit = Assert.Single(_audit.Records);
        Assert.Equal(AuditOutcome.Blocked, audit.Outcome);
        Assert.Equal(403, audit.StatusCode);
    }

    [Fact]
    public async Task Provider_failure_after_the_keep_alive_started_is_an_error_event_without_its_details()
    {
        _keepAliveDelay = TimeSpan.Zero;
        _ollama.BeforeAnswer = async http =>
        {
            await Task.Delay(200);
            http.Response.StatusCode = 500;
            http.Response.Headers["x-leak"] = Secret;
            await http.Response.WriteAsync("internal " + Secret);
        };

        var response = await PostAsync(StreamPrompt("chat-default"));

        var sse = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("\"code\":\"provider_error\"", sse);
        Assert.DoesNotContain(Secret, sse);
        Assert.False(response.Headers.Contains("x-leak"));
        Assert.Equal(AuditOutcome.Error, Assert.Single(_audit.Records).Outcome);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Keep_alive_never_starts_before_the_prompt_is_allowed(bool stream)
    {
        _keepAliveDelay = TimeSpan.Zero;
        var prompt = Prompt.Replace("Hello", "use " + Secret);

        var response = await PostAsync(stream ? prompt.Replace("{\"model\"", "{\"stream\":true,\"model\"") : prompt);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("aegis-inspecting", await response.Content.ReadAsStringAsync(Ct));
        AssertNothingForwarded();
    }

    [Fact]
    public async Task Non_streaming_requests_get_no_keep_alive_and_keep_their_status_codes()
    {
        _keepAliveDelay = TimeSpan.Zero;
        _ollama.BeforeAnswer = _ => Task.Delay(200);
        _ollama.Answer = _ => "token " + Secret;

        var response = await PostAsync(Prompt);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(401)]
    [InlineData(307)]
    public async Task Provider_error_status_is_502_without_its_details(int status)
    {
        _ollama.BeforeAnswer = async http =>
        {
            http.Response.StatusCode = status;
            http.Response.Headers.Location = _vllm.BaseUrl; // a redirect must not be followed
            await http.Response.WriteAsync("internal " + Secret);
        };

        var response = await PostAsync(Prompt);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("provider_error", body);
        Assert.DoesNotContain(Secret, body);
        Assert.True(response.Headers.Contains("x-aegis-request-id"));
        Assert.Empty(_vllm.Requests);
        Assert.Equal(status, Assert.Single(_audit.Records).Details!["provider_status"]);
    }

    [Fact]
    public async Task Malformed_and_oversized_answers_are_502()
    {
        _ollama.BeforeAnswer = http => http.Response.WriteAsync("not json");
        Assert.Equal(HttpStatusCode.BadGateway, (await PostAsync(Prompt)).StatusCode);

        _ollama.BeforeAnswer = http => http.Response.Body.WriteAsync(new byte[ForwardTransforms.MaxResponseBytes + 1]).AsTask();
        Assert.Equal(HttpStatusCode.BadGateway, (await PostAsync(Prompt)).StatusCode);
    }

    [Fact]
    public async Task Connection_dropped_mid_answer_is_502()
    {
        _ollama.BeforeAnswer = async http =>
        {
            await http.Response.WriteAsync("{\"id\":");
            await http.Response.Body.FlushAsync();
            http.Abort();
        };

        Assert.Equal(HttpStatusCode.BadGateway, (await PostAsync(Prompt)).StatusCode);
    }

    [Fact]
    public async Task Unreachable_provider_is_502_and_audited_once()
    {
        await _ollama.DisposeAsync();

        var response = await PostAsync(Prompt);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(AuditOutcome.Error, Assert.Single(_audit.Records).Outcome);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Silent_provider_is_504_before_headers_and_mid_body(bool sendHeadersFirst)
    {
        _timeout = TimeSpan.FromSeconds(1);
        _ollama.BeforeAnswer = async http =>
        {
            if (sendHeadersFirst)
            {
                await http.Response.WriteAsync("{");
                await http.Response.Body.FlushAsync();
            }

            await Task.Delay(Timeout.Infinite, http.RequestAborted);
        };

        var response = await PostAsync(Prompt);

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.Contains("provider_timeout", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Client_disconnect_cancels_the_provider_call_and_is_audited()
    {
        var reached = new TaskCompletionSource();
        var cancelled = new TaskCompletionSource();
        _ollama.BeforeAnswer = async http =>
        {
            http.RequestAborted.Register(() => cancelled.TrySetResult());
            reached.TrySetResult();
            await Task.Delay(Timeout.Infinite, http.RequestAborted);
        };
        var client = await ClientAsync();
        using var cts = new CancellationTokenSource();

        var call = client.PostAsync("/v1/chat/completions", Json(Prompt), cts.Token);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);

        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        for (var i = 0; i < 100 && _audit.Records.Count == 0; i++)
        {
            await Task.Delay(50, Ct);
        }

        Assert.Equal("client_cancelled", Assert.Single(_audit.Records).Details!["error"]);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "feature_not_licensed")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "license_unavailable")]
    public async Task Provider_outside_the_edition_gets_nothing_and_the_refusal_is_audited(HttpStatusCode status, string code)
    {
        _fakeEdition.Providers = p => p.Equals("vllm", StringComparison.OrdinalIgnoreCase) ? new((int)status, code, "refused") : null;

        var response = await PostAsync(Prompt.Replace("chat-default", "big"));

        Assert.Equal(status, response.StatusCode);
        Assert.Contains(code, await response.Content.ReadAsStringAsync(Ct));
        AssertNothingForwarded();
        Assert.Equal((int)status, Assert.Single(_audit.Records).StatusCode);
    }

    /// <summary>Community: no license, an API key, Ollama, and all the protection.</summary>
    [Fact]
    public async Task Community_gateway_works_with_full_protection()
    {
        _edition = new CommunityEdition(new UnusedLicenseStore());
        _callers.Caller = new(Guid.CreateVersion7(), "dev", PrincipalTypes.ApiKey, "key", Guid.CreateVersion7(), [], ["chat:invoke"]);

        var blocked = await PostAsync(Prompt.Replace("Hello", "use " + Secret));
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Contains("aegis_policy_blocked", await blocked.Content.ReadAsStringAsync(Ct));
        AssertNothingForwarded();

        var redacted = await PostAsync(Prompt.Replace("Hello", "Mail alice@acme.com"));
        Assert.Equal(HttpStatusCode.OK, redacted.StatusCode);
        Assert.DoesNotContain("alice@acme.com", Assert.Single(_ollama.Requests).Body);
        Assert.Equal(2, _audit.Records.Count);
    }

    [Fact]
    public async Task Without_team_management_people_are_refused_but_api_keys_work()
    {
        _edition = new CommunityEdition(new UnusedLicenseStore());

        var asUser = await PostAsync(Prompt);
        Assert.Equal(HttpStatusCode.Forbidden, asUser.StatusCode);
        Assert.Contains("team_management", await asUser.Content.ReadAsStringAsync(Ct));
        AssertNothingForwarded();

        _callers.Caller = new(Guid.CreateVersion7(), "dev", PrincipalTypes.ApiKey, "key", Guid.CreateVersion7(), [], ["chat:invoke"]);
        var asKey = await PostAsync(Prompt);
        Assert.Equal(HttpStatusCode.OK, asKey.StatusCode);
    }

    /// <summary>The safety net: a proxy pipeline mapped without the guard must not be able to reach a provider.</summary>
    [Fact]
    public async Task Without_the_guard_the_proxy_has_nowhere_to_forward()
    {
        var client = await ClientAsync(app => app.MapReverseProxy());

        var response = await client.PostAsync("/v1/chat/completions", Json(Prompt), Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertNothingForwarded();
    }

    [Fact]
    public async Task Unvetted_request_assigned_to_a_provider_is_refused_by_the_transforms()
    {
        var client = await ClientAsync(app => app.MapReverseProxy(proxy => proxy.Use((http, next) =>
        {
            Assert.True(http.RequestServices.GetRequiredService<Yarp.ReverseProxy.IProxyStateLookup>().TryGetCluster("ollama", out var cluster));
            http.ReassignProxyRequest(cluster);
            return next(http);
        })));

        var response = await client.PostAsync("/v1/chat/completions", Json(Prompt), Ct);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        AssertNothingForwarded();
    }

    private void AssertNothingForwarded()
    {
        Assert.Empty(_ollama.Requests);
        Assert.Empty(_vllm.Requests);
        Assert.Empty(_bedrock.Requests);
    }

    private static string? Content(JsonDocument body) =>
        body.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();

    private static string StreamPrompt(string alias) =>
        $$"""{"stream":true,"model":"{{alias}}","messages":[{"role":"user","content":"Hello"}]}""";

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private async Task<HttpResponseMessage> PostAsync(string json) =>
        await (await ClientAsync()).PostAsync("/v1/chat/completions", Json(json), Ct);

    private async Task<HttpClient> ClientAsync(Action<WebApplication>? map = null)
    {
        if (_gateway is null)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            builder.Services.AddSingleton<IModelRouteStore>(_routes);
            builder.Services.AddSingleton<IContentInspector>(new ContentInspector([_pii, new SecretPatternDetector()]));
            builder.Services.AddSingleton<IPolicyEngine>(new FakePolicyEngine());
            builder.Services.AddSingleton<IAuditSink>(_audit);
            builder.Services.AddSingleton<ISecurityEventSink>(_securityEvents);
            builder.Services.AddSingleton<IGatewayCallerResolver>(_callers);
            builder.Services.AddSingleton(_edition ?? _fakeEdition);
            builder.Services.AddSingleton(new ProviderEndpoint { Name = "ollama", BaseAddress = new Uri(_ollama.BaseUrl + "/"), RequestTimeout = _timeout });
            builder.Services.AddSingleton(new ProviderEndpoint { Name = "vllm", BaseAddress = new Uri(_vllm.BaseUrl + "/llm/"), RequestTimeout = _timeout, BearerToken = "vllm-key" });
            builder.Services.AddSingleton(new ProviderEndpoint
            {
                Name = "bedrock",
                BaseAddress = new Uri(_bedrock.BaseUrl + "/"),
                RequestTimeout = _timeout,
                Protocol = new BedrockConverseProtocol(
                    new BedrockOptions { Region = "eu-central-1" },
                    ct => _bedrockCredentials(ct),
                    TimeProvider.System,
                    NullLogger<BedrockConverseProtocol>.Instance),
            });
            builder.Services.AddAegisGateway();
            builder.Services.Configure<StreamKeepAliveOptions>(o =>
            {
                o.Delay = _keepAliveDelay;
                o.Interval = TimeSpan.FromMilliseconds(50);
            });
            builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("test", null);
            builder.Services.AddAuthorization();

            _gateway = builder.Build();
            _gateway.UseAuthentication();
            _gateway.UseAuthorization();
            (map ?? (app => app.MapAegisGateway()))(_gateway);
            await _gateway.StartAsync(Ct);
        }

        var client = new HttpClient { BaseAddress = new Uri(_gateway.Urls.Single()) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "aeg_callers_key");
        return client;
    }

    private sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(Request.Headers.ContainsKey("Authorization")
                ? AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity("test")), "test"))
                : AuthenticateResult.NoResult());
    }

    private sealed class FakeCallerResolver : IGatewayCallerResolver
    {
        public GatewayCaller? Caller { get; set; } =
            new(Guid.CreateVersion7(), "dev", PrincipalTypes.User, "alice", null, [], ["chat:invoke"]);

        public Task<(GatewayCaller? Caller, string? Error)> ResolveAsync(ClaimsPrincipal user, CancellationToken cancellationToken) =>
            Task.FromResult((Caller, Caller is null ? "no tenant" : null));
    }

    /// <param name="RawTarget">The request target exactly as it came over the wire, escapes intact.</param>
    private sealed record UpstreamRequest(string PathAndQuery, string RawTarget, Dictionary<string, string> Headers, string Body);

    /// <summary>A model server on a real port that records every request it gets.</summary>
    /// <param name="converse">Answer as Bedrock's Converse API rather than OpenAI Chat Completions.</param>
    private sealed class Upstream(string name, bool converse = false) : IAsyncDisposable
    {
        private WebApplication? _app;

        public ConcurrentQueue<UpstreamRequest> Requests { get; } = [];

        public Func<string, string> Answer { get; set; } = _ => $"hi from {name}";

        /// <summary>Runs before the normal answer; if it starts the response, that is the answer.</summary>
        public Func<HttpContext, Task>? BeforeAnswer { get; set; }

        public string BaseUrl { get; private set; } = "";

        public async Task StartAsync()
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            _app = builder.Build();
            _app.Run(async http =>
            {
                var body = await new StreamReader(http.Request.Body).ReadToEndAsync();
                Requests.Enqueue(new UpstreamRequest(http.Request.Path + http.Request.QueryString.Value,
                    http.Features.Get<IHttpRequestFeature>()!.RawTarget,
                    http.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase), body));

                if (BeforeAnswer is not null)
                {
                    await BeforeAnswer(http);
                    if (http.Response.HasStarted)
                    {
                        return;
                    }
                }

                if (converse)
                {
                    await http.Response.WriteAsJsonAsync(new
                    {
                        output = new { message = new { role = "assistant", content = new[] { new { text = Answer(body) } } } },
                        stopReason = "end_turn",
                        usage = new { inputTokens = 3, outputTokens = 4, totalTokens = 7 },
                    });
                    return;
                }

                await http.Response.WriteAsJsonAsync(new
                {
                    id = "c1",
                    model = "upstream-model",
                    choices = new[] { new { index = 0, message = new { role = "assistant", content = Answer(body) }, finish_reason = "stop" } },
                    usage = new { prompt_tokens = 3, completion_tokens = 4, total_tokens = 7 },
                });
            });
            await _app.StartAsync();
            BaseUrl = _app.Urls.Single();
        }

        public async ValueTask DisposeAsync()
        {
            if (_app is not null)
            {
                await _app.DisposeAsync();
                _app = null;
            }
        }
    }
}
