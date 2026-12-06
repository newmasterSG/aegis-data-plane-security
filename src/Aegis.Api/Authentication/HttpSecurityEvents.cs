using Aegis.Contracts.Security;

namespace Aegis.Api.Authentication;

/// <summary>Builds security events enriched with HTTP context (client IP, user agent, request id, principal).</summary>
internal static class HttpSecurityEvents
{
    public static void Publish(
        HttpContext http,
        string eventType,
        SecuritySeverity severity,
        Dictionary<string, object?>? details = null,
        string? subjectOverride = null)
    {
        var sink = http.RequestServices.GetRequiredService<ISecurityEventSink>();
        var time = http.RequestServices.GetRequiredService<TimeProvider>();
        var user = http.User;

        details ??= [];
        details["method"] = http.Request.Method;
        details["path"] = http.Request.Path.Value;

        sink.Publish(new SecurityEvent
        {
            EventType = eventType,
            Severity = severity,
            OccurredAt = time.GetUtcNow(),
            TenantId = Guid.TryParse(user.Get(AegisClaims.TenantId), out var tenantId) ? tenantId : null,
            PrincipalType = user.Get(AegisClaims.PrincipalType),
            Subject = subjectOverride ?? user.Get(AegisClaims.Subject),
            SourceIp = http.Connection.RemoteIpAddress?.ToString(),
            UserAgent = http.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null,
            RequestId = http.TraceIdentifier,
            Details = details,
        });
    }

    public static void AuthenticationFailed(HttpContext http, string scheme, string reason, string? subject = null) =>
        Publish(http, SecurityEventTypes.AuthenticationFailed, SecuritySeverity.Medium,
            new() { ["scheme"] = scheme, ["reason"] = reason }, subject);
}
