namespace Aegis.Contracts.Security;

/// <summary>
/// Everything a caller can be allowed to do. API keys carry permissions directly (as scopes); people get them
/// through roles (<c>Aegis:Rbac:Roles</c>). Gateway decisions check them in OPA, admin endpoints in ASP.NET.
/// </summary>
public static class Permissions
{
    /// <summary>Send chat completions through the gateway.</summary>
    public const string ChatInvoke = "chat:invoke";

    /// <summary>Send ordinary (non-restricted) PII to models without pseudonymization.</summary>
    public const string PiiAllow = "pii:allow";

    /// <summary>Read audit and security events.</summary>
    public const string AuditRead = "audit:read";

    /// <summary>Read policy versions.</summary>
    public const string PolicyRead = "policy:read";

    /// <summary>Create policy drafts.</summary>
    public const string PolicyWrite = "policy:write";

    /// <summary>Activate (or roll back to) a policy version.</summary>
    public const string PolicyActivate = "policy:activate";

    /// <summary>Create, list and revoke API keys.</summary>
    public const string ApiKeyManage = "apikey:manage";

    /// <summary>View and install the Aegis license.</summary>
    public const string LicenseManage = "license:manage";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        ChatInvoke, PiiAllow, AuditRead, PolicyRead, PolicyWrite, PolicyActivate, ApiKeyManage, LicenseManage,
    };
}
