namespace Aegis.Contracts.Policy;

public enum PolicyVersionStatus
{
    /// <summary>Saved, never activated (or activation was rejected by OPA).</summary>
    Draft,

    /// <summary>The one version OPA is enforcing.</summary>
    Active,

    /// <summary>Was active earlier; can be re-activated (rollback).</summary>
    Archived,
}

public sealed record PolicyVersionInfo(
    Guid Id,
    int Version,
    PolicyVersionStatus Status,
    string Sha256Hex,
    string? Notes,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    string? ActivatedBy,
    DateTimeOffset? ActivatedAt);

public sealed record PolicyVersionDocument(PolicyVersionInfo Info, string Rego);

public interface IPolicyVersionStore
{
    Task<IReadOnlyList<PolicyVersionInfo>> ListAsync(CancellationToken cancellationToken = default);

    Task<PolicyVersionDocument?> GetAsync(int version, CancellationToken cancellationToken = default);

    Task<PolicyVersionDocument?> GetActiveAsync(CancellationToken cancellationToken = default);

    /// <summary>Stores a new draft with the next version number.</summary>
    Task<PolicyVersionInfo> CreateDraftAsync(string rego, string? notes, string createdBy, CancellationToken cancellationToken = default);

    /// <summary>Atomically archives the current active version and marks <paramref name="version"/> active.</summary>
    Task<PolicyVersionInfo> MarkActiveAsync(int version, string activatedBy, CancellationToken cancellationToken = default);
}
