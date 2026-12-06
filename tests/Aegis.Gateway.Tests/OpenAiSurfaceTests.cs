using System.Text;
using System.Text.Json;
using Aegis.Contracts.Models.Chat;
using Aegis.Gateway.OpenAi;
using Aegis.Gateway.Streaming;

namespace Aegis.Gateway.Tests;

public sealed class OpenAiSurfaceTests
{
    private static ChatCompletionRequestDto Parse(string json) =>
        JsonSerializer.Deserialize(json, GatewayJsonContext.Default.ChatCompletionRequestDto)!;

    [Fact]
    public void Maps_valid_request_including_string_stop_and_max_completion_tokens()
    {
        var dto = Parse("""
            {"model":"chat-default","stream":true,"temperature":0.3,"max_completion_tokens":50,"stop":"END",
             "messages":[{"role":"developer","content":"Be brief"},{"role":"user","content":"Hi"}]}
            """);

        Assert.True(OpenAiMapper.TryMapRequest(dto, out var request, out var error), error);
        Assert.True(dto.Stream);
        Assert.Equal("chat-default", request.Model);
        Assert.Equal([ChatRole.System, ChatRole.User], request.Messages.Select(m => m.Role));
        Assert.Equal(50, request.MaxTokens);
        Assert.Equal(["END"], request.Stop);
    }

    [Theory]
    [InlineData("""{"messages":[{"role":"user","content":"x"}]}""", "'model'")]
    [InlineData("""{"model":"m","messages":[]}""", "'messages'")]
    [InlineData("""{"model":"m","messages":[{"role":"tool","content":"x"}]}""", "role")]
    [InlineData("""{"model":"m","messages":[{"role":"user"}]}""", "content")]
    [InlineData("""{"model":"m","temperature":3,"messages":[{"role":"user","content":"x"}]}""", "temperature")]
    [InlineData("""{"model":"m","stop":[1,2],"messages":[{"role":"user","content":"x"}]}""", "stop")]
    public void Rejects_invalid_requests_with_a_specific_message(string json, string expectedFragment)
    {
        Assert.False(OpenAiMapper.TryMapRequest(Parse(json), out _, out var error));
        Assert.Contains(expectedFragment, error);
    }

    [Fact]
    public async Task Sse_writer_emits_openai_chunks_usage_and_done()
    {
        var content = new string('a', 100) + "😀";
        var response = new ChatResponse("r", "chat-default", ChatMessage.Assistant(content), "stop", new TokenUsage(3, 7));
        using var stream = new MemoryStream();

        await SseWriter.WriteAsync(stream, "chatcmpl-x", 1700000000, response, TestContext.Current.CancellationToken);

        var events = Encoding.UTF8.GetString(stream.ToArray())
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e["data: ".Length..])
            .ToList();

        Assert.Equal("[DONE]", events[^1]);
        var chunks = events[..^1].Select(e => JsonDocument.Parse(e).RootElement).ToList();
        Assert.All(chunks, c => Assert.Equal("chat.completion.chunk", c.GetProperty("object").GetString()));

        var text = string.Concat(chunks
            .Where(c => c.GetProperty("choices").GetArrayLength() > 0)
            .Select(c => c.GetProperty("choices")[0].GetProperty("delta"))
            .Where(d => d.TryGetProperty("content", out _))
            .Select(d => d.GetProperty("content").GetString()));
        Assert.Equal(content, text);

        Assert.Contains(chunks, c => c.GetProperty("choices").GetArrayLength() > 0
            && c.GetProperty("choices")[0].TryGetProperty("finish_reason", out var f) && f.GetString() == "stop");
        Assert.Equal(10, chunks[^1].GetProperty("usage").GetProperty("total_tokens").GetInt32());
    }
}
