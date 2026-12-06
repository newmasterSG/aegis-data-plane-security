using System.Text.Json.Serialization;

namespace Aegis.Policy.PolicyModels;

// OPA Data API: POST /v1/data/{package} with {"input": ...} → {"result": {<every rule in the package>}}.
// The input below is the contract the Rego policy is written against; change both together.

internal sealed record OpaQuery(OpaInput Input);

internal sealed record OpaInput(string Direction, OpaCaller Caller, OpaRoute Route, IReadOnlyList<OpaFinding> Findings);

internal sealed record OpaCaller(
    Guid TenantId,
    string Tenant,
    string PrincipalType,
    string Subject,
    Guid? ApiKeyId,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions);

internal sealed record OpaRoute(string Model, string Provider, string ProviderModel);

internal sealed record OpaFinding(string Type, string Category, int Count, double MaxScore);

/// <summary><see cref="Result"/> is absent when the package is undefined (no policy loaded).</summary>
internal sealed record OpaQueryResponse(OpaPackageResult? Result);

internal sealed record OpaPackageResult(OpaDecision? Decision, int? PolicyVersion);

internal sealed record OpaDecision(string? Action, IReadOnlyList<string>? Reasons, IReadOnlyList<string>? Redact);

// Policy API: GET /v1/policies/{id} → {"result": {"id": "...", "raw": "<rego>"}}; PUT body is raw Rego text.
internal sealed record OpaPolicyResponse(OpaPolicyModule? Result);

internal sealed record OpaPolicyModule(string? Id, string? Raw);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(OpaQuery))]
[JsonSerializable(typeof(OpaQueryResponse))]
[JsonSerializable(typeof(OpaPolicyResponse))]
internal sealed partial class OpaJsonContext : JsonSerializerContext;
