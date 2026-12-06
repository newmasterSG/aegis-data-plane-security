using Aegis.Contracts.Models.Chat;

namespace Aegis.Contracts.Abstractions;

/// <summary>
/// Sends an already vetted request to the model backend and hands back the raw answer. Nothing reaches the caller
/// from here: the pipeline still has to inspect what is returned. Bound to a single client request.
/// </summary>
public interface IModelForwarder
{
    /// <summary>False when the provider is unknown or not enabled.</summary>
    bool CanForward(string provider);

    /// <param name="request">The outbound request: provider model name, pseudonymized messages.</param>
    /// <exception cref="ProviderException">The provider could not be reached, timed out or answered badly.</exception>
    Task<ChatResponse> ForwardAsync(string provider, ChatRequest request, CancellationToken cancellationToken = default);
}
