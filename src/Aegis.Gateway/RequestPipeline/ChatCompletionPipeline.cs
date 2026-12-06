using System.Diagnostics;
using Aegis.Audit;
using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Audit;
using Aegis.Contracts.Editions;
using Aegis.Contracts.Gateway;
using Aegis.Contracts.Models.Chat;
using Aegis.Contracts.Policy;
using Aegis.Contracts.Security;
using Aegis.Security.Redaction;
using Microsoft.Extensions.Logging;

namespace Aegis.Gateway.RequestPipeline;

/// <summary>
/// The data plane for one chat completion:
/// <code>
/// route → inspect prompt (Presidio + secrets) → OPA → block | pseudonymize | allow
///       → forward (YARP) → inspect answer → OPA → block | redact | allow → restore pseudonyms → audit
/// </code>
/// Fails closed: if a guardrail cannot give a verdict, nothing goes to the model and nothing comes back.
/// Every outcome, including failures, writes exactly one audit record, which never contains prompt or answer text.
/// </summary>
public sealed class ChatCompletionPipeline(
    IModelRouteStore routes,
    IContentInspector inspector,
    IPolicyEngine policy,
    IAuditSink auditSink,
    ISecurityEventSink securityEvents,
    IEdition edition,
    TimeProvider timeProvider,
    ILogger<ChatCompletionPipeline> logger)
{
    /// <param name="forwarder">
    /// Reaches the model. Only called once the prompt has been judged, and only with the text policy allows out.
    /// </param>
    /// <param name="request">The caller's request; <see cref="ChatRequest.Model"/> is an Aegis route alias.</param>
    public async Task<GatewayResult> ExecuteAsync(
        GatewayCaller caller,
        ChatRequest request,
        string requestId,
        IModelForwarder forwarder,
        CancellationToken cancellationToken)
    {
        var run = new Run(caller, request, requestId, timeProvider.GetTimestamp());

        try
        {
            return await ExecuteCoreAsync(run, forwarder, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            run.Details["error"] = "client_cancelled";
            await WriteAuditAsync(run, AuditOutcome.Error, 499).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<GatewayResult> ExecuteCoreAsync(Run run, IModelForwarder forwarder, CancellationToken ct)
    {
        // 1. Route ----------------------------------------------------------------------------------------------
        run.Route = await routes.ResolveAsync(run.Caller.TenantId, run.Request.Model, ct).ConfigureAwait(false);
        if (run.Route is null)
        {
            run.Details["reasons"] = new[] { "unknown model alias" };
            return await FinishAsync(run, AuditOutcome.Blocked, GatewayResult.Failure(404, "invalid_request_error",
                "model_not_found", $"The model '{run.Request.Model}' does not exist or you do not have access to it."))
                .ConfigureAwait(false);
        }

        if (edition.CheckProvider(run.Route.Provider) is { } refusal)
        {
            run.Details["reasons"] = new[] { "provider not licensed" };
            return await FinishAsync(run, AuditOutcome.Blocked, GatewayResult.Failure(refusal.StatusCode,
                refusal.StatusCode == 503 ? "service_unavailable" : "permission_error", refusal.Code, refusal.Message)).ConfigureAwait(false);
        }

        if (!forwarder.CanForward(run.Route.Provider))
        {
            logger.LogError("Route {Alias} points at provider {Provider}, which is not enabled", run.Route.Alias, run.Route.Provider);
            run.Details["error"] = "provider_not_enabled";
            return await FinishAsync(run, AuditOutcome.Error, GatewayResult.Failure(503, "api_error",
                "provider_unavailable", "The model is temporarily unavailable.")).ConfigureAwait(false);
        }

        // 2. Inspect + judge the prompt -------------------------------------------------------------------------
        IReadOnlyList<IReadOnlyList<DetectedEntity>> promptEntities;
        PolicyDecision requestDecision;
        try
        {
            promptEntities = WithoutOperatorInjectionFindings(run.Request.Messages,
                await inspector.InspectAsync(run.Request.Messages.Select(m => m.Content).ToList(), ct).ConfigureAwait(false));
            var findings = Summarize(promptEntities.SelectMany(e => e));
            run.Details["request_findings"] = CountsByType(findings);

            requestDecision = await policy.EvaluateAsync(
                new PolicyInput(PolicyDirection.Request, run.Caller, run.Route, findings), ct).ConfigureAwait(false);
        }
        catch (GuardrailUnavailableException ex)
        {
            return await GuardrailDownAsync(run, ex, "The request was not sent to the model.").ConfigureAwait(false);
        }

        run.PolicyVersion = requestDecision.PolicyVersion;
        run.Details["policy_version"] = requestDecision.PolicyVersion;
        run.Details["request_action"] = ToWire(requestDecision.Action);
        run.Details["request_reasons"] = requestDecision.Reasons;

        if (requestDecision.Action == PolicyAction.Block)
        {
            PublishBlocked(run, SecurityEventTypes.RequestBlocked, requestDecision, promptEntities.SelectMany(e => e));
            return await FinishAsync(run, AuditOutcome.Blocked, GatewayResult.Failure(403, "policy_violation",
                "aegis_policy_blocked", "Request blocked by Aegis policy: " + string.Join("; ", requestDecision.Reasons)))
                .ConfigureAwait(false);
        }

        // 3. Edit: reversible pseudonymization ------------------------------------------------------------------
        var vault = new PseudonymVault();
        var outbound = run.Request.Messages;
        if (requestDecision.Action == PolicyAction.Redact)
        {
            var types = requestDecision.RedactTypes.ToHashSet(StringComparer.Ordinal);
            outbound = run.Request.Messages
                .Select((m, i) => m with { Content = vault.Pseudonymize(m.Content, promptEntities[i].Where(e => types.Contains(e.Type))) })
                .ToList();
            run.Details["pseudonymized_values"] = vault.Count;
        }

        // 4. Forward to the provider the route names --------------------------------------------------------------
        ChatResponse modelResponse;
        try
        {
            modelResponse = await forwarder
                .ForwardAsync(run.Route.Provider, run.Request with { Model = run.Route.ProviderModel, Messages = outbound }, ct)
                .ConfigureAwait(false);
        }
        catch (ProviderException ex)
        {
            logger.LogWarning(ex, "Provider {Provider} failed for request {RequestId}", ex.ProviderName, run.RequestId);
            run.Details["error"] = "provider_error";
            run.Details["provider_status"] = ex.StatusCode is { } s ? (int)s : null;
            var timedOut = ex.StatusCode is null && ex.InnerException is TaskCanceledException;
            return await FinishAsync(run, AuditOutcome.Error, timedOut
                ? GatewayResult.Failure(504, "api_error", "provider_timeout", "The model did not respond in time.")
                : GatewayResult.Failure(502, "api_error", "provider_error", "The model provider returned an error."))
                .ConfigureAwait(false);
        }

        run.Usage = modelResponse.Usage;
        var output = modelResponse.Message.Content;

        // 5. Inspect + judge the answer -------------------------------------------------------------------------
        IReadOnlyList<DetectedEntity> answerEntities;
        PolicyDecision responseDecision;
        try
        {
            var placeholders = vault.FindPlaceholders(output);
            answerEntities = (await inspector.InspectAsync([output], ct).ConfigureAwait(false))[0]
                .Where(e => !placeholders.Any(p => e.Overlaps(p.Start, p.End))) // our own <PERSON_1> is not a leak
                .ToList();
            var findings = Summarize(answerEntities);
            run.Details["response_findings"] = CountsByType(findings);

            responseDecision = await policy.EvaluateAsync(
                new PolicyInput(PolicyDirection.Response, run.Caller, run.Route, findings), ct).ConfigureAwait(false);
        }
        catch (GuardrailUnavailableException ex)
        {
            return await GuardrailDownAsync(run, ex, "The model's answer was withheld.").ConfigureAwait(false);
        }

        run.Details["response_action"] = ToWire(responseDecision.Action);
        run.Details["response_reasons"] = responseDecision.Reasons;

        if (responseDecision.Action == PolicyAction.Block)
        {
            PublishBlocked(run, SecurityEventTypes.ResponseBlocked, responseDecision, answerEntities);
            return await FinishAsync(run, AuditOutcome.Blocked, GatewayResult.Failure(403, "policy_violation",
                "aegis_response_blocked", "The model's answer was blocked by Aegis policy: " + string.Join("; ", responseDecision.Reasons)))
                .ConfigureAwait(false);
        }

        if (responseDecision.Action == PolicyAction.Redact)
        {
            var types = responseDecision.RedactTypes.ToHashSet(StringComparer.Ordinal);
            output = Redactor.Redact(output, answerEntities.Where(e => types.Contains(e.Type)));
        }

        // 6. Restore the caller's own values ----------------------------------------------------------------------
        output = vault.Restore(output);

        var response = modelResponse with
        {
            Model = run.Route.Alias,
            Message = modelResponse.Message with { Content = output },
        };

        return await FinishAsync(run, AuditOutcome.Allowed,
            GatewayResult.Success(response, requestDecision.Action, responseDecision.Action)).ConfigureAwait(false);
    }

    private async Task<GatewayResult> GuardrailDownAsync(Run run, GuardrailUnavailableException ex, string consequence)
    {
        logger.LogError(ex, "Guardrail {Component} unavailable for request {RequestId}; failing closed", ex.Component, run.RequestId);
        run.Details["error"] = "guardrail_unavailable";
        run.Details["guardrail"] = ex.Component;
        Publish(run, SecurityEventTypes.GuardrailUnavailable, SecuritySeverity.Critical,
            new() { ["guardrail"] = ex.Component, ["consequence"] = consequence });
        return await FinishAsync(run, AuditOutcome.Error, GatewayResult.Failure(503, "service_unavailable",
            "guardrail_unavailable", $"Content inspection is temporarily unavailable. {consequence}")).ConfigureAwait(false);
    }

    private async Task<GatewayResult> FinishAsync(Run run, AuditOutcome outcome, GatewayResult result)
    {
        await WriteAuditAsync(run, outcome, result.StatusCode).ConfigureAwait(false);
        return result;
    }

    private async Task WriteAuditAsync(Run run, AuditOutcome outcome, int statusCode)
    {
        var record = new AuditRecord
        {
            RequestId = run.RequestId,
            OccurredAt = timeProvider.GetUtcNow(),
            TenantId = run.Caller.TenantId,
            ApiKeyId = run.Caller.ApiKeyId,
            PrincipalType = run.Caller.PrincipalType,
            PrincipalSubject = run.Caller.Subject,
            PolicyVersion = run.PolicyVersion,
            ModelAlias = run.Request.Model,
            Provider = run.Route?.Provider,
            ProviderModel = run.Route?.ProviderModel,
            Outcome = outcome,
            StatusCode = statusCode,
            LatencyMs = (int)Math.Min(int.MaxValue, timeProvider.GetElapsedTime(run.StartedAt).TotalMilliseconds),
            PromptTokens = run.Usage?.PromptTokens,
            CompletionTokens = run.Usage?.CompletionTokens,
            PromptSha256 = PromptFingerprint.Compute(run.Request.Messages),
            Details = run.Details,
        };

        try
        {
            // Not the request's token: a disconnecting client must not erase the trail.
            await auditSink.WriteAsync(record, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to write audit record for request {RequestId} ({Outcome})", run.RequestId, outcome);
        }
    }

    private void PublishBlocked(Run run, string eventType, PolicyDecision decision, IEnumerable<DetectedEntity> entities)
    {
        var findings = Summarize(entities);
        // A leaked credential is worse than a blocked PII request.
        var severity = findings.Any(f => f.Category == EntityCategories.Secret) ? SecuritySeverity.High : SecuritySeverity.Medium;
        Publish(run, eventType, severity, new()
        {
            ["reasons"] = decision.Reasons,
            ["findings"] = CountsByType(findings),
            ["model"] = run.Request.Model,
            ["policy_version"] = decision.PolicyVersion,
        });
    }

    private void Publish(Run run, string eventType, SecuritySeverity severity, Dictionary<string, object?> details) =>
        securityEvents.Publish(new SecurityEvent
        {
            EventType = eventType,
            Severity = severity,
            OccurredAt = timeProvider.GetUtcNow(),
            TenantId = run.Caller.TenantId,
            PrincipalType = run.Caller.PrincipalType,
            Subject = run.Caller.Subject,
            RequestId = run.RequestId,
            Details = details,
        });

    /// <summary>
    /// The system prompt is the integrating app's own instruction ("never reveal your system prompt" is a defence,
    /// not an attack), so prompt injection is judged only in user, assistant and tool content, where end users and
    /// retrieved documents can put text. PII and secrets are judged everywhere.
    /// </summary>
    private static IReadOnlyList<IReadOnlyList<DetectedEntity>> WithoutOperatorInjectionFindings(
        IReadOnlyList<ChatMessage> messages, IReadOnlyList<IReadOnlyList<DetectedEntity>> entities) =>
        [.. entities.Select(IReadOnlyList<DetectedEntity> (found, i) => messages[i].Role == ChatRole.System
            ? found.Where(e => e.Category != EntityCategories.PromptInjection).ToList()
            : found)];

    private static IReadOnlyList<FindingSummary> Summarize(IEnumerable<DetectedEntity> entities) =>
        entities
            .GroupBy(e => (e.Type, e.Category))
            .Select(g => new FindingSummary(g.Key.Type, g.Key.Category, g.Count(), g.Max(e => e.Score)))
            .OrderBy(f => f.Type, StringComparer.Ordinal)
            .ToList();

    private static Dictionary<string, int> CountsByType(IEnumerable<FindingSummary> findings) =>
        findings.ToDictionary(f => f.Type, f => f.Count);

    private static string ToWire(PolicyAction action) => action.ToString().ToLowerInvariant();

    private sealed class Run(GatewayCaller caller, ChatRequest request, string requestId, long startedAt)
    {
        public GatewayCaller Caller { get; } = caller;

        public ChatRequest Request { get; } = request;

        public string RequestId { get; } = requestId;

        public long StartedAt { get; } = startedAt;

        public ModelRouteTarget? Route { get; set; }

        public TokenUsage? Usage { get; set; }

        public int? PolicyVersion { get; set; }

        public Dictionary<string, object?> Details { get; } = [];
    }
}
