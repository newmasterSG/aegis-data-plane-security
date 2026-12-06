using System.Diagnostics.CodeAnalysis;
using Aegis.Contracts.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Aegis.Providers;

/// <summary>Marks a provider name as registered, so the resolver can enumerate what is available.</summary>
internal sealed record ProviderRegistration(string Name);

/// <summary>
/// Resolves providers from DI by key. Providers are typed HTTP clients (transient), so each resolution gets an
/// <see cref="HttpClient"/> backed by <see cref="IHttpClientFactory"/>'s pooled, rotated handlers.
/// </summary>
internal sealed class ChatModelProviderResolver(IServiceProvider services, IEnumerable<ProviderRegistration> registrations)
    : IChatModelProviderResolver
{
    private readonly HashSet<string> _names =
        registrations.Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> ProviderNames => _names;

    public bool TryResolve(string providerName, [NotNullWhen(true)] out IChatModelProvider? provider)
    {
        if (_names.TryGetValue(providerName, out var key))
        {
            provider = services.GetRequiredKeyedService<IChatModelProvider>(key);
            return true;
        }

        provider = null;
        return false;
    }

    public IChatModelProvider Resolve(string providerName) =>
        TryResolve(providerName, out var provider)
            ? provider
            : throw new KeyNotFoundException(
                $"No model provider named '{providerName}' is registered. Available: {string.Join(", ", _names)}.");
}
