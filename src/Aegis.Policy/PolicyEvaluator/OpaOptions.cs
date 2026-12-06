using System.ComponentModel.DataAnnotations;

namespace Aegis.Policy.PolicyEvaluator;

public sealed class OpaOptions
{
    public const string SectionName = "Aegis:Policy:Opa";

    [Required, Url]
    public string BaseUrl { get; set; } = "http://localhost:8181";

    /// <summary>
    /// Data path of the gateway package. Aegis reads <c>decision</c> and <c>policy_version</c> from it in one query,
    /// so a decision is always attributed to the exact policy version that made it.
    /// </summary>
    [Required, RegularExpression("^[A-Za-z0-9_]+(/[A-Za-z0-9_]+)*$")]
    public string PackagePath { get; set; } = "aegis/gateway";

    /// <summary>OPA policy module id under which Aegis publishes the active version.</summary>
    [Required, RegularExpression("^[A-Za-z0-9_-]+$")]
    public string ModuleId { get; set; } = "aegis-gateway";

    /// <summary>
    /// Bearer token OPA requires (deploy/opa/authz.rego). Without it anyone who can reach OPA could replace the
    /// policy. Keep it in user-secrets or environment variables.
    /// </summary>
    public string? Token { get; set; }

    /// <summary>OPA answers in microseconds-to-milliseconds; anything slow is a fault.</summary>
    [Range(typeof(TimeSpan), "00:00:00.050", "00:00:30")]
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>How often Aegis checks that OPA still runs the active version (OPA forgets pushed policies on restart).</summary>
    [Range(typeof(TimeSpan), "00:00:05", "01:00:00")]
    public TimeSpan SyncInterval { get; set; } = TimeSpan.FromSeconds(30);
}
