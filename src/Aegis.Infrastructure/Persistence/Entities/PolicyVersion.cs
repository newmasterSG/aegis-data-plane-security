using Aegis.Contracts.Policy;

namespace Aegis.Infrastructure.Persistence.Entities;

/// <summary>
/// One immutable revision of the gateway policy. The Rego text never changes after insert; only the lifecycle
/// fields (status, activation) do. At most one row is <see cref="PolicyVersionStatus.Active"/>.
/// </summary>
public sealed class PolicyVersion
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <summary>1, 2, 3, ... Unique.</summary>
    public int Version { get; set; }

    public required string Rego { get; set; }

    /// <summary>SHA-256 of <see cref="Rego"/>; lets reviewers confirm exactly what was approved.</summary>
    public required byte[] Sha256 { get; set; }

    public PolicyVersionStatus Status { get; set; }

    public string? Notes { get; set; }

    public required string CreatedBy { get; set; }

    /// <summary>Set by the database on insert.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    public string? ActivatedBy { get; set; }

    public DateTimeOffset? ActivatedAt { get; set; }
}
