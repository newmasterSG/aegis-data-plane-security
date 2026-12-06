using System.Diagnostics.CodeAnalysis;

namespace Aegis.Contracts.Abstractions;

/// <summary>Looks up a registered <see cref="IChatModelProvider"/> by its <see cref="IChatModelProvider.Name"/>.</summary>
public interface IChatModelProviderResolver
{
    IReadOnlyCollection<string> ProviderNames { get; }

    bool TryResolve(string providerName, [NotNullWhen(true)] out IChatModelProvider? provider);

    /// <exception cref="KeyNotFoundException">No provider with that name is registered.</exception>
    IChatModelProvider Resolve(string providerName);
}
