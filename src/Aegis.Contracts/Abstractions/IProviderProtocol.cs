using Aegis.Contracts.Models.Chat;

namespace Aegis.Contracts.Abstractions;

/// <summary>
/// How the gateway talks to one provider: where a chat completion goes, what the body looks like, how the answer is
/// read and how the request proves who sent it. Providers that speak the OpenAI Chat Completions API need none:
/// see <see cref="ProviderEndpoint.Protocol"/>. Implementations must be thread-safe.
/// </summary>
public interface IProviderProtocol
{
    /// <summary>
    /// Path of the chat endpoint, relative to <see cref="ProviderEndpoint.BaseAddress"/>, without a leading
    /// <c>/</c>. Values taken from the request, such as the model name, must already be escaped.
    /// </summary>
    string GetChatPath(ChatRequest request);

    /// <summary>The outbound body, built from the contract only, never copied from the caller.</summary>
    byte[] SerializeRequest(ChatRequest request);

    /// <exception cref="ProviderException">The body is not a usable completion.</exception>
    ChatResponse DeserializeResponse(string provider, ReadOnlySpan<byte> body, string requestedModel);

    /// <summary>
    /// Adds the provider's own credential. Called last, when the URI, body and content headers are final, so that a
    /// signature can cover them. Nothing may be changed on the request after this returns.
    /// </summary>
    ValueTask AuthenticateAsync(HttpRequestMessage request, ReadOnlyMemory<byte> body, CancellationToken cancellationToken);
}
