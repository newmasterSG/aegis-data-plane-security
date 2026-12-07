using System.Net.Http.Headers;
using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Models.Chat;

namespace Aegis.Providers.OpenAiCompatible;

/// <summary>
/// The OpenAI Chat Completions API (<c>POST v1/chat/completions</c>), as Ollama and vLLM serve it, with an optional
/// bearer token. What the gateway uses for a <see cref="ProviderEndpoint"/> without its own
/// <see cref="ProviderEndpoint.Protocol"/>.
/// </summary>
public sealed class OpenAiChatProtocol(string? bearerToken = null) : IProviderProtocol
{
    private readonly string? _bearerToken = string.IsNullOrWhiteSpace(bearerToken) ? null : bearerToken;

    /// <summary>The protocol in force for <paramref name="endpoint"/>.</summary>
    public static IProviderProtocol For(ProviderEndpoint endpoint) =>
        endpoint.Protocol ?? new OpenAiChatProtocol(endpoint.BearerToken);

    public string GetChatPath(ChatRequest request) => OpenAiChatCodec.ChatCompletionsPath;

    public byte[] SerializeRequest(ChatRequest request) => OpenAiChatCodec.SerializeRequest(request);

    public ChatResponse DeserializeResponse(string provider, ReadOnlySpan<byte> body, string requestedModel) =>
        OpenAiChatCodec.DeserializeResponse(provider, body, requestedModel);

    public ValueTask AuthenticateAsync(HttpRequestMessage request, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        if (_bearerToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _bearerToken);
        }

        return ValueTask.CompletedTask;
    }
}
