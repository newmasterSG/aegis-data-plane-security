using Aegis.Contracts.Models.Chat;
using Aegis.Providers.Ollama;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aegis.Providers.Tests;

/// <summary>
/// Smoke tests against a real Ollama. Skipped unless <c>AEGIS_LIVE_OLLAMA_URL</c> is set, e.g.
/// <c>$env:AEGIS_LIVE_OLLAMA_URL='http://localhost:11434'; dotnet test --filter-trait "Category=Live"</c>.
/// The model defaults to <c>llama3.2:1b</c>; override with <c>AEGIS_LIVE_OLLAMA_MODEL</c>.
/// </summary>
[Trait("Category", "Live")]
public sealed class LiveOllamaTests
{
    private static readonly string? BaseUrl = Environment.GetEnvironmentVariable("AEGIS_LIVE_OLLAMA_URL");

    private static readonly string Model =
        Environment.GetEnvironmentVariable("AEGIS_LIVE_OLLAMA_MODEL") is { Length: > 0 } model ? model : "llama3.2:1b";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static OllamaChatProvider CreateProvider()
    {
        Assert.SkipWhen(string.IsNullOrWhiteSpace(BaseUrl), "Set AEGIS_LIVE_OLLAMA_URL to run live Ollama tests.");

        var client = new HttpClient
        {
            BaseAddress = new Uri(BaseUrl!.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromMinutes(5),
        };
        return new OllamaChatProvider(client, NullLogger<OllamaChatProvider>.Instance);
    }

    private static ChatRequest PongRequest => new()
    {
        Model = Model,
        Messages = [ChatMessage.User("Reply with exactly one word: pong")],
        Temperature = 0,
        MaxTokens = 16,
    };

    [Fact]
    public async Task Ping_and_model_is_pulled()
    {
        var provider = CreateProvider();

        Assert.True(await provider.PingAsync(Ct));
        Assert.Contains(Model, await provider.ListModelsAsync(Ct));
    }

    [Fact]
    public async Task Complete_returns_text_and_usage()
    {
        var response = await CreateProvider().CompleteAsync(PongRequest, Ct);

        Assert.False(string.IsNullOrWhiteSpace(response.Message.Content));
        Assert.Equal(ChatRole.Assistant, response.Message.Role);
        Assert.NotNull(response.Usage);
        Assert.True(response.Usage.PromptTokens > 0);
    }

    [Fact]
    public async Task Stream_yields_deltas_and_final_usage()
    {
        var chunks = await CreateProvider().StreamAsync(PongRequest, Ct).ToListAsync(Ct);

        Assert.False(string.IsNullOrWhiteSpace(string.Concat(chunks.Select(c => c.ContentDelta))));
        Assert.Contains(chunks, c => c.FinishReason is not null);
        Assert.Contains(chunks, c => c.Usage is { CompletionTokens: > 0 });
    }
}
