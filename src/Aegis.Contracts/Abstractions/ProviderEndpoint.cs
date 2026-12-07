namespace Aegis.Contracts.Abstractions;

/// <summary>
/// Where the gateway forwards chat completions for one enabled provider. A class rather than a record on purpose:
/// a generated <c>ToString</c> would print <see cref="BearerToken"/>.
/// </summary>
public sealed class ProviderEndpoint
{
    /// <summary>Stable provider key, e.g. <c>ollama</c>. Matches <c>model_routes.provider</c>.</summary>
    public required string Name { get; init; }

    /// <summary>Absolute, ends with <c>/</c>. The chat completions path is appended to it.</summary>
    public required Uri BaseAddress { get; init; }

    /// <summary>How long the provider may stay silent before the request times out.</summary>
    public required TimeSpan RequestTimeout { get; init; }

    /// <summary>
    /// The provider's own credential. Never the caller's Aegis key or access token. Only used when
    /// <see cref="Protocol"/> is <c>null</c>.
    /// </summary>
    public string? BearerToken { get; init; }

    /// <summary>
    /// The provider's wire protocol and authentication. <c>null</c>: the OpenAI Chat Completions API
    /// (<c>v1/chat/completions</c>), authenticated with <see cref="BearerToken"/> when one is set.
    /// </summary>
    public IProviderProtocol? Protocol { get; init; }
}
