using System.Net.Http.Json;
using System.Text.Json;
using Aegis.Contracts.Policy;
using Aegis.Contracts.Security;
using Aegis.Policy.PolicyModels;
using Aegis.Policy.Versioning;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Policy.PolicyEvaluator;

/// <summary>
/// Asks Open Policy Agent for an allow / block / redact verdict. OPA receives only metadata (who is calling, their
/// roles and permissions, which route, which entity types were found and how often), never the prompt or the
/// sensitive values themselves. No verdict (OPA down, policy not loaded, unknown action) is a
/// <see cref="GuardrailUnavailableException"/>.
/// </summary>
public sealed class OpaPolicyEngine(
    HttpClient httpClient,
    IOptions<OpaOptions> options,
    IPolicyVersionGuard versionGuard,
    ILogger<OpaPolicyEngine> logger) : IPolicyEngine
{
    public const string ComponentName = "opa";

    public async Task<PolicyDecision> EvaluateAsync(PolicyInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var caller = input.Caller;
        var query = new OpaQuery(new OpaInput(
            Direction: input.Direction == PolicyDirection.Request ? "request" : "response",
            Caller: new OpaCaller(caller.TenantId, caller.TenantSlug, caller.PrincipalType, caller.Subject, caller.ApiKeyId,
                caller.Roles, caller.Permissions),
            Route: new OpaRoute(input.Route.Alias, input.Route.Provider, input.Route.ProviderModel),
            Findings: input.Findings.Select(f => new OpaFinding(f.Type, f.Category, f.Count, f.MaxScore)).ToList()));

        OpaQueryResponse? body;
        try
        {
            using var response = await httpClient
                .PostAsJsonAsync($"v1/data/{options.Value.PackagePath}", query, OpaJsonContext.Default.OpaQuery, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var detail = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                logger.LogWarning("OPA returned {StatusCode}: {Detail}", (int)response.StatusCode, detail);
                throw new GuardrailUnavailableException(ComponentName, $"OPA returned {(int)response.StatusCode}.");
            }

            body = await response.Content.ReadFromJsonAsync(OpaJsonContext.Default.OpaQueryResponse, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GuardrailUnavailableException(ComponentName, "OPA did not answer in time.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new GuardrailUnavailableException(ComponentName, $"OPA is unreachable: {ex.Message}", ex);
        }
        catch (JsonException ex)
        {
            throw new GuardrailUnavailableException(ComponentName, "OPA returned malformed JSON.", ex);
        }

        var decision = body?.Result?.Decision
            ?? throw new GuardrailUnavailableException(ComponentName,
                $"OPA has no decision at '{options.Value.PackagePath}/decision'. Is the Aegis policy loaded?");

        var action = decision.Action switch
        {
            "allow" => PolicyAction.Allow,
            "block" => PolicyAction.Block,
            "redact" => PolicyAction.Redact,
            _ => throw new GuardrailUnavailableException(ComponentName, $"OPA returned unknown action '{decision.Action}'."),
        };

        // Only the approved version may decide. Anything else (OPA restarted empty, or changed out of band) fails
        // closed until the sync loop has put the active version back.
        var version = body.Result.PolicyVersion;
        if (!await versionGuard.ConfirmAsync(version, cancellationToken).ConfigureAwait(false))
        {
            logger.LogError("OPA answered with policy version {OpaVersion}, which is not the active version", version);
            throw new GuardrailUnavailableException(ComponentName,
                $"OPA is enforcing policy version {version?.ToString() ?? "<none>"}, not the active version.");
        }

        return new PolicyDecision(action, decision.Reasons ?? [], decision.Redact ?? [], version);
    }
}
