using System.Net.Http.Headers;
using Aegis.Providers.OpenAiCompatible;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Providers.Vllm;

/// <summary>vLLM's OpenAI-compatible server (<c>vllm serve</c>).</summary>
public sealed class VllmChatProvider(HttpClient httpClient, IOptions<VllmOptions> options, ILogger<VllmChatProvider> logger)
    : OpenAiCompatibleChatProvider(httpClient, logger)
{
    private readonly string? _apiKey = string.IsNullOrWhiteSpace(options.Value.ApiKey) ? null : options.Value.ApiKey;

    public override string Name => ProviderNames.Vllm;

    public override async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        var models = await GetJsonAsync("v1/models", OpenAiJsonContext.Default.OpenAiModelList, cancellationToken)
            .ConfigureAwait(false);
        return models.Data?.Select(m => m.Id).ToList() ?? [];
    }

    public override Task<bool> PingAsync(CancellationToken cancellationToken = default) =>
        ProbeAsync("health", cancellationToken);

    protected override void PrepareRequest(HttpRequestMessage request)
    {
        if (_apiKey is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        }
    }
}
