namespace Aegis.Licensing;

/// <summary>
/// The paid features, as license tokens name them. Everything else is Aegis Community
/// (<see cref="Contracts.Editions.CommunityEdition"/>): free, without a license and without a request limit. That
/// includes the gateway itself and every security function: inspection, redaction, secret blocking, policy
/// enforcement, audit, key revocation and policy activation (including rollback).
/// </summary>
/// <remarks>
/// Some features are sold with an edition but do not exist in the code yet. They are listed so that licenses issued
/// today (offline ones can run for a year) already include them.
/// </remarks>
public static class LicenseFeature
{
    // --- Professional ----------------------------------------------------------------------------------------------

    /// <summary>More than one administrator may create API keys.</summary>
    public const string MultipleAdministrators = "multiple_administrators";

    /// <summary>People (Keycloak / OIDC) may use the gateway, not only API keys.</summary>
    public const string TeamManagement = "team_management";

    /// <summary>Author OPA policies. Activating or rolling back existing versions is never licensed.</summary>
    public const string AdvancedPolicies = "advanced_policies";

    /// <summary>Providers beyond <see cref="Contracts.Editions.CommunityEdition.Providers"/>.</summary>
    public const string MoreProviders = "more_providers";

    /// <summary>Not enforced separately: roles come from Keycloak, and safety functions must not depend on a license.</summary>
    public const string Rbac = "rbac";

    /// <summary>Not enforced separately: new versions need <see cref="AdvancedPolicies"/>, and rollback must always work.</summary>
    public const string PolicyVersioning = "policy_versioning";

    /// <summary>Not built yet.</summary>
    public const string AdvancedAudit = "advanced_audit";

    /// <summary>Not built yet.</summary>
    public const string AdvancedRouting = "advanced_routing";

    /// <summary>Not built yet. Secret detection is not part of it: that stays on in every edition.</summary>
    public const string SensitiveData = "sensitive_data";

    // --- Enterprise ------------------------------------------------------------------------------------------------

    /// <summary>API keys for more than one tenant.</summary>
    public const string MultiTenant = "multi_tenant";

    /// <summary>SAML and SCIM. Not built yet; Keycloak sign-in is not part of it.</summary>
    public const string Sso = "sso";

    /// <summary>Not built yet.</summary>
    public const string McpGateway = "mcp_gateway";

    /// <summary>Not built yet.</summary>
    public const string AgentIdentity = "agent_identity";

    /// <summary>Not built yet.</summary>
    public const string Siem = "siem";

    /// <summary>Not built yet.</summary>
    public const string HighAvailability = "high_availability";

    public static IReadOnlySet<string> Professional { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        MultipleAdministrators, TeamManagement, AdvancedPolicies, MoreProviders, Rbac, PolicyVersioning, AdvancedAudit,
        AdvancedRouting, SensitiveData,
    };

    /// <summary>Professional plus the Enterprise features.</summary>
    public static IReadOnlySet<string> Enterprise { get; } = new HashSet<string>(Professional, StringComparer.Ordinal)
    {
        MultiTenant, Sso, McpGateway, AgentIdentity, Siem, HighAvailability,
    };

    public static IReadOnlySet<string> All => Enterprise;

    /// <summary>The smallest edition that includes a feature, for messages.</summary>
    public static string EditionOf(string feature) =>
        Professional.Contains(feature) ? "Aegis Professional" : "Aegis Enterprise";
}
