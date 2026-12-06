using System.Text.RegularExpressions;
using Aegis.Contracts.Policy;
using Aegis.Contracts.Security;
using Microsoft.Extensions.Logging;

namespace Aegis.Policy.Versioning;

public enum PolicyActivationStatus
{
    Activated,
    AlreadyActive,
    NotFound,

    /// <summary>OPA refused to compile it; the previous version is still enforced.</summary>
    Rejected,
}

public sealed record PolicyActivationResult(PolicyActivationStatus Status, PolicyVersionInfo? Version = null, string? Error = null);

/// <summary>
/// Policy lifecycle: drafts are stored in PostgreSQL with a monotonically increasing version; activating one
/// publishes it to OPA (which validates it) and records who did it. Postgres is the source of truth and OPA is
/// re-synced from it, so a restarted or tampered OPA converges back to the approved policy.
/// </summary>
public sealed partial class PolicyVersionService(
    IPolicyVersionStore store,
    OpaPolicyAdmin opa,
    ISecurityEventSink securityEvents,
    ActivePolicyTracker tracker,
    TimeProvider timeProvider,
    ILogger<PolicyVersionService> logger)
{
    public const string SystemActor = "system";
    public const int MaxPolicyBytes = 256 * 1024;

    private const string BootstrapResource = "Aegis.Policy.Bootstrap.gateway.rego";

    /// <summary>Validates and stores a draft. Returns the error instead of a version when the text is unacceptable.</summary>
    public async Task<(PolicyVersionInfo? Version, string? Error)> CreateDraftAsync(
        string rego, string? notes, string actor, CancellationToken cancellationToken = default)
    {
        if (Validate(rego) is { } error)
        {
            return (null, error);
        }

        var version = await store.CreateDraftAsync(Normalize(rego), notes, actor, cancellationToken).ConfigureAwait(false);
        Publish(SecurityEventTypes.PolicyVersionCreated, SecuritySeverity.Info, actor,
            new() { ["version"] = version.Version, ["sha256"] = version.Sha256Hex });
        return (version, null);
    }

    public async Task<PolicyActivationResult> ActivateAsync(int version, string actor, CancellationToken cancellationToken = default)
    {
        var document = await store.GetAsync(version, cancellationToken).ConfigureAwait(false);
        if (document is null)
        {
            return new PolicyActivationResult(PolicyActivationStatus.NotFound);
        }

        if (document.Info.Status == PolicyVersionStatus.Active)
        {
            return new PolicyActivationResult(PolicyActivationStatus.AlreadyActive, document.Info);
        }

        PolicyVersionInfo activated;
        await tracker.PublishLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            tracker.BeginActivation(version);
            var published = await opa.PutModuleAsync(Compose(document.Rego, version), cancellationToken).ConfigureAwait(false);
            if (!published.Accepted)
            {
                Publish(SecurityEventTypes.PolicyActivationRejected, SecuritySeverity.Medium, actor,
                    new() { ["version"] = version, ["error"] = published.Error });
                return new PolicyActivationResult(PolicyActivationStatus.Rejected, document.Info, published.Error);
            }

            // OPA first (it validates), then the database. If the database write fails, the sync loop puts OPA back
            // on the version the database still calls active.
            activated = await store.MarkActiveAsync(version, actor, cancellationToken).ConfigureAwait(false);
            tracker.SetExpected(version);
        }
        finally
        {
            tracker.EndActivation();
            tracker.PublishLock.Release();
        }

        // A human changing what the gateway enforces is high-impact; the system bootstrapping version 1 is not.
        Publish(SecurityEventTypes.PolicyVersionActivated, actor == SystemActor ? SecuritySeverity.Info : SecuritySeverity.High, actor,
            new() { ["version"] = version, ["sha256"] = activated.Sha256Hex });
        logger.LogWarning("Policy version {Version} activated by {Actor}", version, actor);
        return new PolicyActivationResult(PolicyActivationStatus.Activated, activated);
    }

    /// <summary>
    /// Makes OPA enforce the active version. On first run (empty database) imports the bundled policy as version 1.
    /// </summary>
    public async Task EnsureSyncedAsync(CancellationToken cancellationToken = default)
    {
        var active = await store.GetActiveAsync(cancellationToken).ConfigureAwait(false);
        if (active is null)
        {
            var (draft, error) = await CreateDraftAsync(ReadBootstrapPolicy(), "Bootstrapped from policies/aegis/gateway.rego",
                SystemActor, cancellationToken).ConfigureAwait(false);
            if (draft is null)
            {
                throw new InvalidOperationException($"Bundled policy is invalid: {error}");
            }

            var result = await ActivateAsync(draft.Version, SystemActor, cancellationToken).ConfigureAwait(false);
            if (result.Status != PolicyActivationStatus.Activated)
            {
                throw new InvalidOperationException($"Bundled policy could not be activated: {result.Error}");
            }

            return;
        }

        string? current;
        await tracker.PublishLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Re-read under the lock: an activation may have finished while we waited.
            active = await store.GetActiveAsync(cancellationToken).ConfigureAwait(false) ?? active;
            var expected = Compose(active.Rego, active.Info.Version);
            tracker.SetExpected(active.Info.Version);

            current = await opa.GetModuleAsync(cancellationToken).ConfigureAwait(false);
            if (current == expected)
            {
                return;
            }

            var published = await opa.PutModuleAsync(expected, cancellationToken).ConfigureAwait(false);
            if (!published.Accepted)
            {
                throw new InvalidOperationException($"OPA rejected active policy version {active.Info.Version}: {published.Error}");
            }
        }
        finally
        {
            tracker.PublishLock.Release();
        }

        // An empty OPA (restart) is routine; a *different* module means someone changed OPA out of band.
        var tampered = current is not null;
        Publish(SecurityEventTypes.PolicyDriftRepaired, tampered ? SecuritySeverity.High : SecuritySeverity.Info, SystemActor,
            new() { ["version"] = active.Info.Version, ["opa_had_module"] = tampered });
        logger.Log(tampered ? LogLevel.Warning : LogLevel.Information,
            "Re-published policy version {Version} to OPA (OPA had {State})", active.Info.Version, tampered ? "a different module" : "no module");
    }

    /// <summary>
    /// The text actually sent to OPA: the stored policy plus a generated <c>policy_version</c> rule, so the version
    /// travels inside the same module as the decision and every decision can be attributed exactly.
    /// </summary>
    public static string Compose(string rego, int version) =>
        $"{Normalize(rego).TrimEnd()}\n\n# Added by Aegis on activation; do not define this rule in the policy.\npolicy_version := {version}\n";

    public static string? Validate(string? rego)
    {
        if (string.IsNullOrWhiteSpace(rego))
        {
            return "Policy text is empty.";
        }

        if (System.Text.Encoding.UTF8.GetByteCount(rego) > MaxPolicyBytes)
        {
            return $"Policy is larger than {MaxPolicyBytes / 1024} KB.";
        }

        if (!PackageLine().IsMatch(rego))
        {
            return "Policy must declare 'package aegis.gateway'.";
        }

        if (ReservedRule().IsMatch(rego))
        {
            return "'policy_version' is reserved: Aegis adds it on activation.";
        }

        return null;
    }

    private static string Normalize(string rego) => rego.Replace("\r\n", "\n");

    private static string ReadBootstrapPolicy()
    {
        using var stream = typeof(PolicyVersionService).Assembly.GetManifestResourceStream(BootstrapResource)
            ?? throw new InvalidOperationException($"Embedded resource {BootstrapResource} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private void Publish(string type, SecuritySeverity severity, string actor, Dictionary<string, object?> details) =>
        securityEvents.Publish(new SecurityEvent
        {
            EventType = type,
            Severity = severity,
            OccurredAt = timeProvider.GetUtcNow(),
            PrincipalType = actor == SystemActor ? "system" : "user",
            Subject = actor,
            Details = details,
        });

    [GeneratedRegex(@"^\s*package\s+aegis\.gateway\s*$", RegexOptions.Multiline)]
    private static partial Regex PackageLine();

    [GeneratedRegex(@"^\s*policy_version\b", RegexOptions.Multiline)]
    private static partial Regex ReservedRule();
}
