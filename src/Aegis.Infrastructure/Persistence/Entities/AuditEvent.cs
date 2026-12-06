using Aegis.Contracts.Audit;

namespace Aegis.Infrastructure.Persistence.Entities;

/// <summary>
/// One gateway decision. Append-only. By design it stores <b>no raw prompt or completion text</b>, only a hash of the
/// prompt (to correlate repeats without retaining content) plus metadata.
/// </summary>
/// <remarks>
/// Tenant and key ids are deliberately not foreign keys: the audit trail must outlive the tenants and keys it
/// mentions, and audit inserts must never fail because of a concurrent admin change.
/// </remarks>
public sealed class AuditEvent
{
    public const int PromptHashLength = 32;

    public Guid Id { get; init; } = Guid.CreateVersion7();

    public DateTimeOffset OccurredAt { get; set; }

    public Guid? TenantId { get; set; }

    public Guid? ApiKeyId { get; set; }

    /// <summary><c>api_key</c> or <c>user</c>.</summary>
    public string? PrincipalType { get; set; }

    /// <summary>API key id or OIDC subject.</summary>
    public string? PrincipalSubject { get; set; }

    /// <summary>Policy version that made the request-side decision.</summary>
    public int? PolicyVersion { get; set; }

    /// <summary>Correlation id for the HTTP request (e.g. the trace id).</summary>
    public required string RequestId { get; set; }

    public string? ModelAlias { get; set; }

    public string? Provider { get; set; }

    public string? ProviderModel { get; set; }

    public AuditOutcome Outcome { get; set; }

    /// <summary>HTTP status returned to the client.</summary>
    public int? StatusCode { get; set; }

    public int? LatencyMs { get; set; }

    public int? PromptTokens { get; set; }

    public int? CompletionTokens { get; set; }

    /// <summary>SHA-256 of the normalized prompt; exactly <see cref="PromptHashLength"/> bytes when present.</summary>
    public byte[]? PromptSha256 { get; set; }

    /// <summary>Structured extras as a JSON object (findings, policy ids, error codes). Stored as <c>jsonb</c>.</summary>
    public string? Details { get; set; }
}
