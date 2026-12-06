namespace Aegis.Contracts.Audit;

public enum AuditOutcome
{
    /// <summary>Request passed every check and was served by a model (possibly with redaction).</summary>
    Allowed,

    /// <summary>Aegis refused the request or withheld the response (policy, unknown model).</summary>
    Blocked,

    /// <summary>Request was allowed but failed (provider error, guardrail unavailable, client cancelled).</summary>
    Error,
}

/// <summary>
/// One gateway decision, as handed to <see cref="IAuditSink"/>. Must never carry raw prompt or completion text:
/// <see cref="Details"/> holds entity types and counts, decisions and reasons only.
/// </summary>
public sealed record AuditRecord
{
    public required string RequestId { get; init; }

    public required DateTimeOffset OccurredAt { get; init; }

    public Guid? TenantId { get; init; }

    public Guid? ApiKeyId { get; init; }

    /// <summary><c>api_key</c> or <c>user</c>.</summary>
    public string? PrincipalType { get; init; }

    /// <summary>API key id or OIDC subject: who made the request.</summary>
    public string? PrincipalSubject { get; init; }

    public int? PolicyVersion { get; init; }

    public string? ModelAlias { get; init; }

    public string? Provider { get; init; }

    public string? ProviderModel { get; init; }

    public required AuditOutcome Outcome { get; init; }

    public int? StatusCode { get; init; }

    public int? LatencyMs { get; init; }

    public int? PromptTokens { get; init; }

    public int? CompletionTokens { get; init; }

    public byte[]? PromptSha256 { get; init; }

    /// <summary>Serialized to a JSON object. Values must be JSON-friendly (strings, numbers, lists, dictionaries).</summary>
    public IReadOnlyDictionary<string, object?>? Details { get; init; }
}

public interface IAuditSink
{
    Task WriteAsync(AuditRecord record, CancellationToken cancellationToken = default);
}
