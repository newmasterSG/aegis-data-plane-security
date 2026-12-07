using System.Net;
using System.Text.Json;
using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Models.Chat;
using Aegis.Providers.Bedrock;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Aegis.Providers.Tests;

public sealed class BedrockTests
{
    private const string Converse = """
        {"output":{"message":{"role":"assistant","content":[{"reasoningContent":{"reasoningText":{"text":"hmm"}}},{"text":"Hello"},{"text":" there"}]}},
         "stopReason":"max_tokens","usage":{"inputTokens":12,"outputTokens":5,"totalTokens":17},"metrics":{"latencyMs":321}}
        """;

    private static readonly AwsCredentials Credentials = new("AKIDTEST", "test-secret", "test-session");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ServiceProvider BuildProvider(Dictionary<string, string?> settings, FakeHttpMessageHandler? handler = null)
    {
        settings.TryAdd("Aegis:Providers:Ollama:Enabled", "false");
        settings.TryAdd("Aegis:Providers:Bedrock:Enabled", "true");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddAegisProviders(configuration);
        AwsCredentialSource credentials = _ => ValueTask.FromResult(Credentials);
        services.AddSingleton(credentials);

        if (handler is not null)
        {
            services.AddHttpClient<BedrockChatProvider>().ConfigurePrimaryHttpMessageHandler(() => handler);
        }

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    // --- Converse wire format ---------------------------------------------------------------------------------------

    [Fact]
    public void System_messages_are_hoisted_and_consecutive_turns_merged()
    {
        var request = new ChatRequest
        {
            Model = "amazon.nova-lite-v1:0",
            Messages =
            [
                ChatMessage.System("Be brief."),
                ChatMessage.User("Hi"),
                ChatMessage.User("Who are you?"),
                ChatMessage.Assistant("A model."),
                ChatMessage.System("Answer in English."),
                ChatMessage.User("Thanks"),
            ],
            MaxTokens = 100,
            Temperature = 0.2,
            Stop = ["END"],
        };

        using var body = JsonDocument.Parse(BedrockConverseCodec.SerializeRequest(request));
        var root = body.RootElement;

        Assert.Equal(["Be brief.", "Answer in English."], root.GetProperty("system").EnumerateArray().Select(b => b.GetProperty("text").GetString()));
        var messages = root.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(["user", "assistant", "user"], messages.Select(m => m.GetProperty("role").GetString()));
        Assert.Equal(["Hi", "Who are you?"], messages[0].GetProperty("content").EnumerateArray().Select(b => b.GetProperty("text").GetString()));
        var inference = root.GetProperty("inferenceConfig");
        Assert.Equal(100, inference.GetProperty("maxTokens").GetInt32());
        Assert.Equal(0.2, inference.GetProperty("temperature").GetDouble());
        Assert.Equal("END", inference.GetProperty("stopSequences")[0].GetString());
        Assert.False(inference.TryGetProperty("topP", out _));
        Assert.False(root.TryGetProperty("model", out _)); // the model is in the path, not the body
    }

    [Fact]
    public void Without_parameters_no_inference_config_or_system_is_sent()
    {
        using var body = JsonDocument.Parse(BedrockConverseCodec.SerializeRequest(
            new ChatRequest { Model = "m", Messages = [ChatMessage.User("Hi")] }));

        Assert.Equal(["messages"], body.RootElement.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void Answer_keeps_only_text_and_maps_stop_reason_and_usage()
    {
        var response = BedrockConverseCodec.DeserializeResponse("bedrock", Encoding(Converse), "amazon.nova-lite-v1:0");

        Assert.Equal("Hello there", response.Message.Content);
        Assert.Equal(ChatRole.Assistant, response.Message.Role);
        Assert.Equal("length", response.FinishReason);
        Assert.Equal(new TokenUsage(12, 5), response.Usage);
        Assert.Equal("amazon.nova-lite-v1:0", response.Model);
    }

    [Theory]
    [InlineData("end_turn", "stop")]
    [InlineData("stop_sequence", "stop")]
    [InlineData("guardrail_intervened", "content_filter")]
    [InlineData("content_filtered", "content_filter")]
    [InlineData("something_new", "something_new")]
    public void Stop_reasons_use_the_openai_vocabulary(string stopReason, string finishReason) =>
        Assert.Equal(finishReason, BedrockConverseCodec.MapStopReason(stopReason));

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"stopReason":"end_turn"}""")]
    public void Unusable_answers_are_provider_errors(string body) =>
        Assert.Throws<ProviderException>(() => BedrockConverseCodec.DeserializeResponse("bedrock", Encoding(body), "m"));

    [Fact]
    public void Model_ids_and_arns_are_escaped_into_one_path_segment()
    {
        Assert.Equal("model/amazon.nova-lite-v1%3A0/converse", BedrockConverseCodec.ConversePath("amazon.nova-lite-v1:0"));
        Assert.Equal(
            "model/arn%3Aaws%3Abedrock%3Aeu-central-1%3A1%3Ainference-profile%2Feu.x/converse",
            BedrockConverseCodec.ConversePath("arn:aws:bedrock:eu-central-1:1:inference-profile/eu.x"));
    }

    // --- Registration and provider ----------------------------------------------------------------------------------

    [Fact]
    public void Enabled_bedrock_is_registered_with_a_signing_endpoint_and_a_health_check()
    {
        using var sp = BuildProvider(new() { ["Aegis:Providers:Bedrock:Region"] = "eu-central-1" });

        Assert.Equal([ProviderNames.Bedrock], sp.GetRequiredService<IChatModelProviderResolver>().ProviderNames);
        var endpoint = Assert.Single(sp.GetServices<ProviderEndpoint>());
        Assert.Equal("https://bedrock-runtime.eu-central-1.amazonaws.com/", endpoint.BaseAddress.AbsoluteUri);
        Assert.IsType<BedrockConverseProtocol>(endpoint.Protocol);
        Assert.Null(endpoint.BearerToken);
    }

    [Theory]
    [InlineData(null, null, "Region")]
    [InlineData("Frankfurt", null, "Region")]
    [InlineData("eu-central-1", "both", "not both")]
    public void Invalid_options_fail_validation(string? region, string? both, string failure)
    {
        var settings = new Dictionary<string, string?> { ["Aegis:Providers:Bedrock:Region"] = region };
        if (both is not null)
        {
            settings["Aegis:Providers:Bedrock:ApiKey"] = "key";
            settings["Aegis:Providers:Bedrock:Profile"] = "prod";
        }

        using var sp = BuildProvider(settings);

        var ex = Assert.Throws<OptionsValidationException>(() => sp.GetRequiredService<IOptions<BedrockOptions>>().Value);
        Assert.Contains(ex.Failures, f => f.Contains(failure));
    }

    [Fact]
    public async Task Completion_is_sent_to_converse_signed_for_the_region()
    {
        var handler = FakeHttpMessageHandler.Json(Converse);
        using var sp = BuildProvider(new() { ["Aegis:Providers:Bedrock:Region"] = "eu-central-1" }, handler);
        var provider = sp.GetRequiredService<IChatModelProviderResolver>().Resolve("bedrock");

        var response = await provider.CompleteAsync(
            new ChatRequest { Model = "eu.anthropic.claude-sonnet-4-5-20250929-v1:0", Messages = [ChatMessage.User("ping")] }, Ct);

        Assert.Equal("Hello there", response.Message.Content);
        var sent = handler.LastRequest;
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal(
            "https://bedrock-runtime.eu-central-1.amazonaws.com/model/eu.anthropic.claude-sonnet-4-5-20250929-v1%3A0/converse",
            sent.Uri.AbsoluteUri);
        Assert.Matches(
            @"^AWS4-HMAC-SHA256 Credential=AKIDTEST/\d{8}/eu-central-1/bedrock/aws4_request, SignedHeaders=content-type;host;x-amz-date;x-amz-security-token, Signature=[0-9a-f]{64}$",
            sent.Authorization);
        Assert.Equal("test-session", sent.Headers["x-amz-security-token"]);
    }

    [Fact]
    public async Task Api_key_is_sent_as_a_bearer_token_instead_of_a_signature()
    {
        var handler = FakeHttpMessageHandler.Json(Converse);
        using var sp = BuildProvider(new()
        {
            ["Aegis:Providers:Bedrock:Region"] = "us-east-1",
            ["Aegis:Providers:Bedrock:ApiKey"] = "bedrock-api-key",
        }, handler);

        await sp.GetRequiredService<IChatModelProviderResolver>().Resolve("bedrock")
            .CompleteAsync(new ChatRequest { Model = "m", Messages = [ChatMessage.User("ping")] }, Ct);

        Assert.Equal("Bearer bedrock-api-key", handler.LastRequest.Authorization);
        Assert.False(handler.LastRequest.Headers.ContainsKey("x-amz-date"));
    }

    [Fact]
    public async Task Models_are_listed_from_the_control_plane_and_ping_uses_it()
    {
        var handler = FakeHttpMessageHandler.Json("""
            {"modelSummaries":[{"modelId":"amazon.nova-lite-v1:0","outputModalities":["TEXT"]},{"modelId":"anthropic.claude-3-haiku-20240307-v1:0"}]}
            """);
        using var sp = BuildProvider(new()
        {
            ["Aegis:Providers:Bedrock:Region"] = "eu-central-1",
            ["Aegis:Providers:Bedrock:ControlPlaneUrl"] = "https://vpce-1.bedrock.eu-central-1.vpce.amazonaws.com",
        }, handler);
        var provider = sp.GetRequiredService<IChatModelProviderResolver>().Resolve("bedrock");

        Assert.Equal(["amazon.nova-lite-v1:0", "anthropic.claude-3-haiku-20240307-v1:0"], await provider.ListModelsAsync(Ct));
        Assert.True(await provider.PingAsync(Ct));
        Assert.Equal(
            "https://vpce-1.bedrock.eu-central-1.vpce.amazonaws.com/foundation-models?byOutputModality=TEXT",
            handler.LastRequest.Uri.AbsoluteUri);
        Assert.StartsWith("AWS4-HMAC-SHA256 ", handler.LastRequest.Authorization);
    }

    [Fact]
    public async Task Errors_name_the_aws_error_type_but_never_echo_the_body()
    {
        var handler = new FakeHttpMessageHandler(_ =>
        {
            var response = FakeHttpMessageHandler.JsonResponse("""{"message":"Too many tokens: my secret prompt"}""", HttpStatusCode.TooManyRequests);
            response.Headers.Add("x-amzn-ErrorType", "ThrottlingException:http://internal.amazon.com/coral/com.amazon.bedrock/");
            return response;
        });
        using var sp = BuildProvider(new() { ["Aegis:Providers:Bedrock:Region"] = "eu-central-1" }, handler);
        var provider = sp.GetRequiredService<IChatModelProviderResolver>().Resolve("bedrock");

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.CompleteAsync(new ChatRequest { Model = "m", Messages = [ChatMessage.User("my secret prompt")] }, Ct));

        Assert.True(ex.IsTransient);
        Assert.Equal(HttpStatusCode.TooManyRequests, ex.StatusCode);
        Assert.Contains("ThrottlingException", ex.Message);
        Assert.DoesNotContain("secret", ex.Message);
        Assert.False(await provider.PingAsync(Ct));
    }

    [Fact]
    public async Task Missing_aws_credentials_make_ping_fail_rather_than_throw()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Aegis:Providers:Ollama:Enabled"] = "false",
            ["Aegis:Providers:Bedrock:Enabled"] = "true",
            ["Aegis:Providers:Bedrock:Region"] = "eu-central-1",
        }).Build();
        var handler = FakeHttpMessageHandler.Json("{}");
        var services = new ServiceCollection().AddLogging();
        services.AddAegisProviders(configuration);
        AwsCredentialSource missing = _ => throw new InvalidOperationException("no credentials");
        services.AddSingleton(missing);
        services.AddHttpClient<BedrockChatProvider>().ConfigurePrimaryHttpMessageHandler(() => handler);
        await using var sp = services.BuildServiceProvider();

        Assert.False(await sp.GetRequiredService<IChatModelProviderResolver>().Resolve("bedrock").PingAsync(Ct));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void Credentials_do_not_print_their_secret() =>
        Assert.DoesNotContain("test-secret", Credentials.ToString());

    private static byte[] Encoding(string json) => System.Text.Encoding.UTF8.GetBytes(json);
}
