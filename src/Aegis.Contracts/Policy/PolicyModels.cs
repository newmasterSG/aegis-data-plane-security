using Aegis.Contracts.Gateway;

namespace Aegis.Contracts.Policy;

/// <summary>Which side of the model call is being judged.</summary>
public enum PolicyDirection
{
    /// <summary>The caller's prompt, before it reaches the model.</summary>
    Request,

    /// <summary>The model's output, before it reaches the caller.</summary>
    Response,
}

public enum PolicyAction
{
    /// <summary>Pass through unchanged.</summary>
    Allow,

    /// <summary>Refuse. Nothing is sent onward.</summary>
    Block,

    /// <summary>
    /// Edit, then pass. On requests the listed entity types are reversibly pseudonymized (the model sees
    /// <c>&lt;PERSON_1&gt;</c>, the caller gets the real value back); on responses they are redacted one-way.
    /// </summary>
    Redact,
}

/// <summary>
/// Aggregated findings of one type. Policy only ever sees types, counts and scores, <b>never the sensitive values</b>.
/// </summary>
public sealed record FindingSummary(string Type, string Category, int Count, double MaxScore);

public sealed record PolicyInput(
    PolicyDirection Direction,
    GatewayCaller Caller,
    ModelRouteTarget Route,
    IReadOnlyList<FindingSummary> Findings);

/// <param name="PolicyVersion">Version of the policy that produced the decision, for the audit trail.</param>
public sealed record PolicyDecision(
    PolicyAction Action,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> RedactTypes,
    int? PolicyVersion = null)
{
    public static PolicyDecision Allow { get; } = new(PolicyAction.Allow, [], []);
}

/// <summary>Decides allow / block / redact. The production implementation is Open Policy Agent.</summary>
public interface IPolicyEngine
{
    /// <exception cref="Security.GuardrailUnavailableException">No verdict could be obtained. Callers must fail closed.</exception>
    Task<PolicyDecision> EvaluateAsync(PolicyInput input, CancellationToken cancellationToken = default);
}
