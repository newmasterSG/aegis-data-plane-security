using Aegis.Contracts.Security;

namespace Aegis.Infrastructure.Persistence.Entities;

/// <summary>Row in <c>security_events</c>. Append-only; see <see cref="SecurityEvent"/>.</summary>
public sealed class SecurityEventEntry
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public DateTimeOffset OccurredAt { get; set; }

    public required string EventType { get; set; }

    public SecuritySeverity Severity { get; set; }

    public Guid? TenantId { get; set; }

    public string? PrincipalType { get; set; }

    public string? Subject { get; set; }

    public string? SourceIp { get; set; }

    public string? UserAgent { get; set; }

    public string? RequestId { get; set; }

    /// <summary>JSON object, stored as <c>jsonb</c>.</summary>
    public string? Details { get; set; }
}
