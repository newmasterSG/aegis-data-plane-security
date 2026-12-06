namespace Aegis.Contracts.Security;

public enum SecuritySeverity
{
    Info,
    Low,
    Medium,
    High,
    Critical,
}

/// <summary>Event type names. Dotted, stable: SIEM rules match on them.</summary>
public static class SecurityEventTypes
{
    public const string AuthenticationFailed = "auth.failed";
    public const string AuthorizationDenied = "authz.denied";
    public const string RequestBlocked = "policy.request_blocked";
    public const string ResponseBlocked = "policy.response_blocked";
    public const string GuardrailUnavailable = "guardrail.unavailable";
    public const string ApiKeyCreated = "apikey.created";
    public const string ApiKeyRevoked = "apikey.revoked";
    public const string PolicyVersionCreated = "policy.version_created";
    public const string PolicyVersionActivated = "policy.version_activated";
    public const string PolicyActivationRejected = "policy.activation_rejected";
    public const string PolicyDriftRepaired = "policy.drift_repaired";
    public const string LicenseInstalled = "license.installed";
    public const string LicenseStatusChanged = "license.status_changed";
}

/// <summary>
/// Something a security team should be able to see and alert on: failed logins, denied access, blocked prompts,
/// guardrail outages, and changes to keys and policies. Like audit records, never carries prompt text or secrets.
/// </summary>
public sealed record SecurityEvent
{
    public required string EventType { get; init; }

    public required SecuritySeverity Severity { get; init; }

    public required DateTimeOffset OccurredAt { get; init; }

    public Guid? TenantId { get; init; }

    public string? PrincipalType { get; init; }

    /// <summary>API key id, OIDC subject, or for failed authentication the non-secret key prefix.</summary>
    public string? Subject { get; init; }

    public string? SourceIp { get; init; }

    public string? UserAgent { get; init; }

    public string? RequestId { get; init; }

    public IReadOnlyDictionary<string, object?>? Details { get; init; }
}

/// <summary>
/// Accepts security events without blocking the caller. Implementations buffer and persist asynchronously and must
/// never throw into the request path.
/// </summary>
public interface ISecurityEventSink
{
    void Publish(SecurityEvent securityEvent);
}
