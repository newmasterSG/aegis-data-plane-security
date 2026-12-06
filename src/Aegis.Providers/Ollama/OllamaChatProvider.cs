using Aegis.Providers.OpenAiCompatible;
using Microsoft.Extensions.Logging;

namespace Aegis.Providers.Ollama;

/// <summary>
/// Ollama via its OpenAI-compatible endpoint (<c>/v1/chat/completions</c>). Model listing and liveness use
/// Ollama's native API.
/// </summary>
public sealed class OllamaChatProvider(HttpClient httpClient, ILogger<OllamaChatProvider> logger)
    : OpenAiCompatibleChatProvider(httpClient, logger)
{
    public override string Name => ProviderNames.Ollama;

    public override async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        var tags = await GetJsonAsync("api/tags", OpenAiJsonContext.Default.OllamaTagList, cancellationToken)
            .ConfigureAwait(false);
        return tags.Models?.Select(m => m.Name).ToList() ?? [];
    }

    public override Task<bool> PingAsync(CancellationToken cancellationToken = default) =>
        ProbeAsync("api/version", cancellationToken);
}
