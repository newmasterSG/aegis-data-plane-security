using System.Net;
using System.Text.Json;
using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Models.Chat;
using Aegis.Providers.Ollama;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aegis.Providers.Tests;

/// <summary>
/// Exercises the shared OpenAI-compatible wire logic through <see cref="OllamaChatProvider"/>; vLLM uses the same
/// base class.
/// </summary>
public sealed class OpenAiCompatibleChatProviderTests
{
    private static readonly ChatRequest SampleRequest = new()
    {
        Model = "llama3.2:1b",
        Messages = [ChatMessage.System("Be brief."), ChatMessage.User("Hi")],
        Temperature = 0.2,
        MaxTokens = 64,
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static OllamaChatProvider CreateProvider(FakeHttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://ollama.test/") }, NullLogger<OllamaChatProvider>.Instance);

    [Fact]
    public async Task CompleteAsync_sends_openai_request_and_maps_response()
    {
        var handler = FakeHttpMessageHandler.Json("""
            {
              "id": "chatcmpl-1",
              "object": "chat.completion",
              "model": "llama3.2:1b",
              "choices": [ { "index": 0, "message": { "role": "assistant", "content": "Hello!" }, "finish_reason": "stop" } ],
              "usage": { "prompt_tokens": 12, "completion_tokens": 3, "total_tokens": 15 }
            }
            """);

        var response = await CreateProvider(handler).CompleteAsync(SampleRequest, Ct);

        Assert.Equal("chatcmpl-1", response.Id);
        Assert.Equal("llama3.2:1b", response.Model);
        Assert.Equal(ChatMessage.Assistant("Hello!"), response.Message);
        Assert.Equal("stop", response.FinishReason);
        Assert.Equal(new TokenUsage(12, 3), response.Usage);

        var request = handler.LastRequest;
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("http://ollama.test/v1/chat/completions", request.Uri.ToString());

        using var body = JsonDocument.Parse(request.Body!);
        var root = body.RootElement;
        Assert.Equal("llama3.2:1b", root.GetProperty("model").GetString());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal(64, root.GetProperty("max_tokens").GetInt32());
        Assert.Equal(0.2, root.GetProperty("temperature").GetDouble());
        Assert.False(root.TryGetProperty("stream_options", out _));
        Assert.False(root.TryGetProperty("top_p", out _)); // unset options are omitted, not sent as null

        var messages = root.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(["system", "user"], messages.Select(m => m.GetProperty("role").GetString()));
        Assert.Equal("Hi", messages[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task CompleteAsync_maps_5xx_to_transient_ProviderException_with_upstream_message()
    {
        var handler = FakeHttpMessageHandler.Json("""{"error":{"message":"model runner crashed","type":"server_error"}}""",
            HttpStatusCode.InternalServerError);

        var ex = await Assert.ThrowsAsync<ProviderException>(() => CreateProvider(handler).CompleteAsync(SampleRequest, Ct));

        Assert.Equal("ollama", ex.ProviderName);
        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
        Assert.True(ex.IsTransient);
        Assert.Contains("model runner crashed", ex.Message);
    }

    [Fact]
    public async Task CompleteAsync_maps_404_to_non_transient_ProviderException_using_native_error_shape()
    {
        var handler = FakeHttpMessageHandler.Json("""{"error":"model \"nope\" not found, try pulling it first"}""",
            HttpStatusCode.NotFound);

        var ex = await Assert.ThrowsAsync<ProviderException>(() => CreateProvider(handler).CompleteAsync(SampleRequest, Ct));

        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
        Assert.False(ex.IsTransient);
        Assert.Contains("not found, try pulling it first", ex.Message);
    }

    [Fact]
    public async Task CompleteAsync_maps_connection_failure_to_transient_ProviderException()
    {
        var handler = FakeHttpMessageHandler.Throws(new HttpRequestException("No connection could be made"));

        var ex = await Assert.ThrowsAsync<ProviderException>(() => CreateProvider(handler).CompleteAsync(SampleRequest, Ct));

        Assert.True(ex.IsTransient);
        Assert.Null(ex.StatusCode);
        Assert.IsType<HttpRequestException>(ex.InnerException);
    }

    [Fact]
    public async Task CompleteAsync_rejects_completion_without_choices()
    {
        var handler = FakeHttpMessageHandler.Json("""{"id":"x","model":"m","choices":[]}""");

        await Assert.ThrowsAsync<ProviderException>(() => CreateProvider(handler).CompleteAsync(SampleRequest, Ct));
    }

    [Fact]
    public async Task StreamAsync_parses_sse_deltas_finish_reason_and_usage()
    {
        // Mirrors a real Ollama/vLLM stream: role-only opener, SSE comment, blank separators, content deltas,
        // a finish chunk, then a usage-only chunk (include_usage) and [DONE].
        var handler = FakeHttpMessageHandler.EventStream("""
            data: {"id":"c1","model":"llama3.2:1b","choices":[{"index":0,"delta":{"role":"assistant","content":""},"finish_reason":null}]}

            : keep-alive

            data: {"id":"c1","model":"llama3.2:1b","choices":[{"index":0,"delta":{"content":"Hello"},"finish_reason":null}]}

            data:{"id":"c1","model":"llama3.2:1b","choices":[{"index":0,"delta":{"content":" world"},"finish_reason":null}]}

            data: {"id":"c1","model":"llama3.2:1b","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}

            data: {"id":"c1","model":"llama3.2:1b","choices":[],"usage":{"prompt_tokens":9,"completion_tokens":2,"total_tokens":11}}

            data: [DONE]

            """);

        var chunks = await CreateProvider(handler).StreamAsync(SampleRequest, Ct).ToListAsync(Ct);

        Assert.Equal("Hello world", string.Concat(chunks.Select(c => c.ContentDelta)));
        Assert.Equal("stop", Assert.Single(chunks, c => c.FinishReason is not null).FinishReason);
        Assert.Equal(new TokenUsage(9, 2), Assert.Single(chunks, c => c.Usage is not null).Usage);
        Assert.All(chunks, c => Assert.Equal("c1", c.Id));

        using var body = JsonDocument.Parse(handler.LastRequest.Body!);
        Assert.True(body.RootElement.GetProperty("stream").GetBoolean());
        Assert.True(body.RootElement.GetProperty("stream_options").GetProperty("include_usage").GetBoolean());
    }

    [Fact]
    public async Task StreamAsync_throws_when_stream_ends_without_done_marker()
    {
        var handler = FakeHttpMessageHandler.EventStream("""
            data: {"id":"c1","model":"m","choices":[{"index":0,"delta":{"content":"Hel"},"finish_reason":null}]}

            """);

        var ex = await Assert.ThrowsAsync<ProviderException>(async () =>
            await CreateProvider(handler).StreamAsync(SampleRequest, Ct).ToListAsync(Ct));

        Assert.True(ex.IsTransient);
        Assert.Contains("[DONE]", ex.Message);
    }

    [Fact]
    public async Task StreamAsync_surfaces_mid_stream_error_events()
    {
        var handler = FakeHttpMessageHandler.EventStream("""
            data: {"id":"c1","model":"m","choices":[{"index":0,"delta":{"content":"Hel"},"finish_reason":null}]}

            data: {"error":{"message":"CUDA out of memory","type":"internal_error"}}

            """);

        var ex = await Assert.ThrowsAsync<ProviderException>(async () =>
            await CreateProvider(handler).StreamAsync(SampleRequest, Ct).ToListAsync(Ct));

        Assert.Contains("CUDA out of memory", ex.Message);
    }

    [Fact]
    public async Task StreamAsync_maps_error_status_before_streaming()
    {
        var handler = FakeHttpMessageHandler.Json("""{"error":{"message":"server busy"}}""", HttpStatusCode.ServiceUnavailable);

        var ex = await Assert.ThrowsAsync<ProviderException>(async () =>
            await CreateProvider(handler).StreamAsync(SampleRequest, Ct).ToListAsync(Ct));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.True(ex.IsTransient);
    }

    [Fact]
    public async Task Caller_cancellation_propagates_as_cancellation_not_ProviderException()
    {
        var handler = FakeHttpMessageHandler.Json("{}");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateProvider(handler).CompleteAsync(SampleRequest, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await CreateProvider(handler).StreamAsync(SampleRequest, cts.Token).ToListAsync(Ct));
    }

    [Fact]
    public async Task Ollama_ListModelsAsync_reads_native_tags_endpoint()
    {
        var handler = FakeHttpMessageHandler.Json("""
            {"models":[{"name":"llama3.2:1b","size":1321098329},{"name":"qwen2.5:0.5b","size":397821319}]}
            """);

        var models = await CreateProvider(handler).ListModelsAsync(Ct);

        Assert.Equal(["llama3.2:1b", "qwen2.5:0.5b"], models);
        Assert.Equal("http://ollama.test/api/tags", handler.LastRequest.Uri.ToString());
    }

    [Fact]
    public async Task Ollama_PingAsync_is_true_on_2xx_and_false_when_unreachable()
    {
        Assert.True(await CreateProvider(FakeHttpMessageHandler.Json("""{"version":"0.12.0"}""")).PingAsync(Ct));
        Assert.False(await CreateProvider(FakeHttpMessageHandler.Json("{}", HttpStatusCode.BadGateway)).PingAsync(Ct));
        Assert.False(await CreateProvider(FakeHttpMessageHandler.Throws(new HttpRequestException("refused"))).PingAsync(Ct));
    }
}
