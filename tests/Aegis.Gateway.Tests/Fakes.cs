using System.Net;
using System.Text.RegularExpressions;
using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Audit;
using Aegis.Contracts.Editions;
using Aegis.Contracts.Gateway;
using Aegis.Contracts.Licensing;
using Aegis.Contracts.Models.Chat;
using Aegis.Contracts.Policy;
using Aegis.Contracts.Security;

namespace Aegis.Gateway.Tests;

internal sealed class FakeRouteStore : IModelRouteStore
{
    public Dictionary<string, ModelRouteTarget> Routes { get; } = new()
    {
        ["chat-default"] = new ModelRouteTarget("chat-default", "fake", "fake-model-1b"),
    };

    public Task<ModelRouteTarget?> ResolveAsync(Guid tenantId, string alias, CancellationToken cancellationToken = default) =>
        Task.FromResult(Routes.GetValueOrDefault(alias));
}

internal sealed class FakeForwarder : IModelForwarder
{
    public List<ChatRequest> Requests { get; } = [];

    /// <summary>Produces the model's answer from the (possibly pseudonymized) request it received.</summary>
    public Func<ChatRequest, string> Answer { get; set; } = _ => "Hello!";

    public Exception? Throw { get; set; }

    public bool CanForward(string provider) => provider == "fake";

    public Task<ChatResponse> ForwardAsync(string provider, ChatRequest request, CancellationToken cancellationToken = default)
    {
        Assert.Equal("fake", provider);
        Requests.Add(request);
        if (Throw is not null)
        {
            throw Throw;
        }

        return Task.FromResult(new ChatResponse("resp-1", request.Model, ChatMessage.Assistant(Answer(request)), "stop",
            new TokenUsage(10, 5)));
    }
}

/// <summary>Stands in for Presidio: known names are PERSON, anything email-shaped is EMAIL_ADDRESS.</summary>
internal sealed partial class FakePiiDetector : IContentDetector
{
    public HashSet<string> People { get; } = ["Alice Smith", "Bob"];

    public bool Down { get; set; }

    /// <summary>Simulates NER mislabelling our own placeholders as names.</summary>
    public bool FlagPlaceholders { get; set; }

    public string Name => "fake-presidio";

    public Task<IReadOnlyList<DetectedEntity>> DetectAsync(string text, CancellationToken cancellationToken = default)
    {
        if (Down)
        {
            throw new GuardrailUnavailableException("presidio", "down");
        }

        var found = new List<DetectedEntity>();
        foreach (var person in People)
        {
            for (var i = text.IndexOf(person, StringComparison.Ordinal); i >= 0; i = text.IndexOf(person, i + 1, StringComparison.Ordinal))
            {
                found.Add(new DetectedEntity("PERSON", EntityCategories.Pii, i, i + person.Length, 0.85, Name));
            }
        }

        found.AddRange(EmailRegex().Matches(text).Select(m =>
            new DetectedEntity("EMAIL_ADDRESS", EntityCategories.Pii, m.Index, m.Index + m.Length, 1.0, Name)));

        if (FlagPlaceholders)
        {
            found.AddRange(PlaceholderRegex().Matches(text).Select(m =>
                new DetectedEntity("PERSON", EntityCategories.Pii, m.Index, m.Index + m.Length, 0.6, Name)));
        }

        return Task.FromResult<IReadOnlyList<DetectedEntity>>(found);
    }

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"<[A-Z_]+_\d+>")]
    private static partial Regex PlaceholderRegex();
}

/// <summary>Mirrors policies/aegis/gateway.rego closely enough to drive the pipeline.</summary>
internal sealed class FakePolicyEngine : IPolicyEngine
{
    public List<PolicyInput> Inputs { get; } = [];

    public Task<PolicyDecision> EvaluateAsync(PolicyInput input, CancellationToken cancellationToken = default)
    {
        Inputs.Add(input);

        var secrets = input.Findings.Where(f => f.Category == EntityCategories.Secret).ToList();
        if (secrets.Count > 0)
        {
            return Task.FromResult(new PolicyDecision(PolicyAction.Block,
                secrets.Select(s => $"secret detected: {s.Type}").ToList(), [], PolicyVersion: 7));
        }

        var injections = input.Findings.Where(f => f.Category == EntityCategories.PromptInjection).ToList();
        if (input.Direction == PolicyDirection.Request && injections.Count > 0)
        {
            return Task.FromResult(new PolicyDecision(PolicyAction.Block,
                injections.Select(s => $"prompt injection detected: {s.Type}").ToList(), [], PolicyVersion: 7));
        }

        var pii = input.Findings.Where(f => f.Category == EntityCategories.Pii).Select(f => f.Type).ToList();
        return Task.FromResult(pii.Count > 0
            ? new PolicyDecision(PolicyAction.Redact, pii.Select(t => $"PII: {t}").ToList(), pii, PolicyVersion: 7)
            : PolicyDecision.Allow with { PolicyVersion = 7 });
    }
}

internal sealed class FakeAuditSink : IAuditSink
{
    public List<AuditRecord> Records { get; } = [];

    public Task WriteAsync(AuditRecord record, CancellationToken cancellationToken = default)
    {
        Records.Add(record);
        return Task.CompletedTask;
    }
}

internal sealed class FakeSecurityEventSink : ISecurityEventSink
{
    public List<SecurityEvent> Events { get; } = [];

    public void Publish(SecurityEvent securityEvent) => Events.Add(securityEvent);
}

/// <summary>Everything is allowed unless a test refuses it.</summary>
internal sealed class FakeEdition : IEdition
{
    public EditionRefusal? People { get; set; }

    public Func<string, EditionRefusal?> Providers { get; set; } = _ => null;

    public EditionRefusal? CheckPeopleOnGateway() => People;

    public EditionRefusal? CheckProvider(string provider) => Providers(provider);

    public EditionRefusal? CheckPolicyAuthoring() => null;

    public Task<EditionRefusal?> CheckApiKeyCreationAsync(string administrator, bool isPrimaryTenant, CancellationToken cancellationToken = default) =>
        Task.FromResult<EditionRefusal?>(null);
}

/// <summary>For <see cref="CommunityEdition"/> where the administrator seat must not be touched.</summary>
internal sealed class UnusedLicenseStore : ILicenseStore
{
    public Task<StoredLicense> GetAsync(CancellationToken cancellationToken = default) => throw Unexpected();

    public Task SaveTokenAsync(string? token, CancellationToken cancellationToken = default) => throw Unexpected();

    public Task<string> ClaimAdministratorAsync(string administrator, CancellationToken cancellationToken = default) => throw Unexpected();

    public Task ResetAdministratorAsync(CancellationToken cancellationToken = default) => throw Unexpected();

    private static InvalidOperationException Unexpected() => new("The gateway must not use the license store.");
}

internal static class ProviderErrors
{
    public static ProviderException Http500() =>
        new("fake", "fake returned 500", HttpStatusCode.InternalServerError, isTransient: true);

    public static ProviderException Timeout() =>
        new("fake", "timed out", isTransient: true, innerException: new TaskCanceledException());
}
