using Aegis.Contracts.Models.Chat;

namespace Aegis.Contracts.Abstractions;

/// <summary>
/// A backend that serves chat models (Ollama, vLLM, cloud APIs, ...). Implementations must be
/// thread-safe; they are registered as singletons-per-name and resolved through
/// <see cref="IChatModelProviderResolver"/>.
/// </summary>
public interface IChatModelProvider
{
    /// <summary>Stable provider key, e.g. <c>ollama</c> or <c>vllm</c>. Matches <c>model_routes.provider</c>.</summary>
    string Name { get; }

    Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default);

    IAsyncEnumerable<ChatStreamChunk> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default);

    /// <summary>Cheap liveness probe. Returns <c>false</c> instead of throwing when the backend is unreachable.</summary>
    Task<bool> PingAsync(CancellationToken cancellationToken = default);
}
