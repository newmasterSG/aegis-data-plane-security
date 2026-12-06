using System.Text.Json;
using Aegis.Api.Authentication;
using Aegis.Contracts.Editions;
using Aegis.Contracts.Policy;
using Aegis.Contracts.Security;
using Aegis.Infrastructure.Persistence;
using Aegis.Infrastructure.Persistence.Entities;
using Aegis.Policy.Versioning;
using Aegis.Security.ApiKeys;
using Microsoft.EntityFrameworkCore;

namespace Aegis.Api.Endpoints;

/// <summary>
/// Control-plane endpoints, each guarded by one permission: identity (<c>/v1/me</c>), policy versions,
/// API keys, security events and the audit trail. The license endpoints belong to the enterprise module.
/// </summary>
internal static class AdminEndpoints
{
    public sealed record CreatePolicyRequest(string? Rego, string? Notes);

    public sealed record CreateApiKeyRequest(string? Tenant, string? Name, string[]? Scopes, int? ExpiresInDays);

    public static IEndpointRouteBuilder MapAegisAdmin(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/me", (HttpContext http) => Results.Ok(new
        {
            principal_type = http.User.Get(AegisClaims.PrincipalType),
            subject = http.User.Get(AegisClaims.Subject),
            name = http.User.Get(AegisClaims.Name),
            tenant = http.User.Get(AegisClaims.Tenant),
            roles = http.User.GetAll(AegisClaims.Role),
            permissions = http.User.GetAll(AegisClaims.Permission),
        })).RequireAuthorization();

        var admin = app.MapGroup("/v1/admin");

        // --- policy versions ----------------------------------------------------------------------------------
        admin.MapGet("/policies", async (IPolicyVersionStore store, CancellationToken ct) =>
            Results.Ok(await store.ListAsync(ct))).RequireAuthorization(Permissions.PolicyRead);

        admin.MapGet("/policies/active", async (IPolicyVersionStore store, CancellationToken ct) =>
            await store.GetActiveAsync(ct) is { } doc ? Results.Ok(doc) : Results.NotFound())
            .RequireAuthorization(Permissions.PolicyRead);

        admin.MapGet("/policies/{version:int}", async (int version, IPolicyVersionStore store, CancellationToken ct) =>
            await store.GetAsync(version, ct) is { } doc ? Results.Ok(doc) : Results.NotFound())
            .RequireAuthorization(Permissions.PolicyRead);

        admin.MapPost("/policies", async (CreatePolicyRequest body, HttpContext http, PolicyVersionService policies, IEdition edition, CancellationToken ct) =>
        {
            // Only authoring depends on the edition. Activation does not: a lapsed license must never block a rollback.
            if (edition.CheckPolicyAuthoring() is { } refusal)
            {
                return Problem(refusal.StatusCode, refusal.Code, refusal.Message);
            }

            var (version, error) = await policies.CreateDraftAsync(body.Rego ?? string.Empty, body.Notes, http.User.Actor(), ct);
            return version is null
                ? Problem(400, "invalid_policy", error!)
                : Results.Created($"/v1/admin/policies/{version.Version}", version);
        }).RequireAuthorization(Permissions.PolicyWrite);

        admin.MapPost("/policies/{version:int}/activate", async (int version, HttpContext http, PolicyVersionService policies, CancellationToken ct) =>
        {
            var result = await policies.ActivateAsync(version, http.User.Actor(), ct);
            return result.Status switch
            {
                PolicyActivationStatus.Activated or PolicyActivationStatus.AlreadyActive =>
                    Results.Ok(new { status = result.Status.ToString().ToLowerInvariant(), version = result.Version }),
                PolicyActivationStatus.NotFound => Results.NotFound(),
                _ => Problem(422, "policy_rejected", $"OPA rejected version {version}; the previous version is still active. {result.Error}"),
            };
        }).RequireAuthorization(Permissions.PolicyActivate);

        // --- API keys ------------------------------------------------------------------------------------------
        admin.MapGet("/api-keys", async (string? tenant, AegisDbContext db, CancellationToken ct) =>
            Results.Ok(await db.ApiKeys.AsNoTracking()
                .Where(k => tenant == null || k.Tenant!.Slug == tenant)
                .OrderByDescending(k => k.CreatedAt)
                .Select(k => new
                {
                    id = k.Id,
                    tenant = k.Tenant!.Slug,
                    name = k.Name,
                    key_prefix = k.KeyPrefix,
                    scopes = k.Scopes,
                    created_at = k.CreatedAt,
                    expires_at = k.ExpiresAt,
                    revoked_at = k.RevokedAt,
                })
                .ToListAsync(ct)))
            .RequireAuthorization(Permissions.ApiKeyManage);

        admin.MapPost("/api-keys", async (CreateApiKeyRequest body, HttpContext http, AegisDbContext db, IEdition edition, TimeProvider time, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.Tenant) || string.IsNullOrWhiteSpace(body.Name))
            {
                return Problem(400, "invalid_request", "'tenant' and 'name' are required.");
            }

            var scopes = body.Scopes ?? [Permissions.ChatInvoke];
            var unknown = scopes.Where(s => !Permissions.All.Contains(s)).ToList();
            if (unknown.Count > 0)
            {
                return Problem(400, "invalid_scopes", $"Unknown scopes: {string.Join(", ", unknown)}.");
            }

            if (body.ExpiresInDays is <= 0 or > 3650)
            {
                return Problem(400, "invalid_request", "'expires_in_days' must be between 1 and 3650.");
            }

            var tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Slug == body.Tenant, ct);
            if (tenant is null)
            {
                return Problem(404, "tenant_not_found", $"Tenant '{body.Tenant}' does not exist.");
            }

            var primaryTenantId = await db.Tenants.OrderBy(t => t.CreatedAt).ThenBy(t => t.Id).Select(t => t.Id).FirstAsync(ct);
            var administrator = $"{http.User.Get(AegisClaims.PrincipalType)}:{http.User.Get(AegisClaims.Subject)}";
            if (await edition.CheckApiKeyCreationAsync(administrator, tenant.Id == primaryTenantId, ct) is { } refusal)
            {
                return Problem(refusal.StatusCode, refusal.Code, refusal.Message);
            }

            var generated = ApiKeyCodec.Generate();
            var entity = new ApiKey
            {
                TenantId = tenant.Id,
                Name = body.Name.Trim(),
                KeyPrefix = generated.KeyPrefix,
                KeyHash = generated.KeyHash,
                Scopes = scopes.Distinct().ToList(),
                ExpiresAt = body.ExpiresInDays is { } days ? time.GetUtcNow().AddDays(days) : null,
            };
            db.ApiKeys.Add(entity);
            await db.SaveChangesAsync(ct);

            HttpSecurityEvents.Publish(http, SecurityEventTypes.ApiKeyCreated, SecuritySeverity.Low, new()
            {
                ["api_key_id"] = entity.Id, ["tenant"] = tenant.Slug, ["scopes"] = entity.Scopes, ["actor"] = http.User.Actor(),
            });

            return Results.Created($"/v1/admin/api-keys/{entity.Id}", new
            {
                id = entity.Id,
                key = generated.Key, // shown once; only the hash is stored
                key_prefix = entity.KeyPrefix,
                tenant = tenant.Slug,
                scopes = entity.Scopes,
                expires_at = entity.ExpiresAt,
            });
        }).RequireAuthorization(Permissions.ApiKeyManage);

        admin.MapPost("/api-keys/{id:guid}/revoke", async (Guid id, HttpContext http, AegisDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var revoked = await db.ApiKeys
                .Where(k => k.Id == id && k.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(k => k.RevokedAt, time.GetUtcNow()), ct);

            if (revoked == 0)
            {
                return await db.ApiKeys.AnyAsync(k => k.Id == id, ct) ? Results.NoContent() : Results.NotFound();
            }

            HttpSecurityEvents.Publish(http, SecurityEventTypes.ApiKeyRevoked, SecuritySeverity.Low,
                new() { ["api_key_id"] = id, ["actor"] = http.User.Actor() });
            return Results.NoContent();
        }).RequireAuthorization(Permissions.ApiKeyManage);

        // --- security events and audit -----------------------------------------------------------------------
        admin.MapGet("/security-events", async (string? type, string? severity, DateTimeOffset? since, int? limit, AegisDbContext db, CancellationToken ct) =>
        {
            var query = db.SecurityEvents.AsNoTracking();
            if (!string.IsNullOrEmpty(type))
            {
                query = query.Where(e => e.EventType == type);
            }

            if (Enum.TryParse<SecuritySeverity>(severity, ignoreCase: true, out var minSeverity))
            {
                var allowed = Enum.GetValues<SecuritySeverity>().Where(s => s >= minSeverity).ToList();
                query = query.Where(e => allowed.Contains(e.Severity));
            }

            if (since is { } from)
            {
                query = query.Where(e => e.OccurredAt >= from);
            }

            var rows = await query.OrderByDescending(e => e.OccurredAt).Take(Math.Clamp(limit ?? 100, 1, 1000)).ToListAsync(ct);
            return Results.Ok(rows.Select(e => new
            {
                id = e.Id,
                occurred_at = e.OccurredAt,
                event_type = e.EventType,
                severity = e.Severity.ToString().ToLowerInvariant(),
                tenant_id = e.TenantId,
                principal_type = e.PrincipalType,
                subject = e.Subject,
                source_ip = e.SourceIp,
                request_id = e.RequestId,
                details = ParseJson(e.Details),
            }));
        }).RequireAuthorization(Permissions.AuditRead);

        admin.MapGet("/audit-events", async (int? limit, AegisDbContext db, CancellationToken ct) =>
        {
            var rows = await db.AuditEvents.AsNoTracking()
                .OrderByDescending(e => e.OccurredAt)
                .Take(Math.Clamp(limit ?? 100, 1, 1000))
                .ToListAsync(ct);
            return Results.Ok(rows.Select(e => new
            {
                id = e.Id,
                occurred_at = e.OccurredAt,
                request_id = e.RequestId,
                tenant_id = e.TenantId,
                principal_type = e.PrincipalType,
                principal_subject = e.PrincipalSubject,
                model = e.ModelAlias,
                provider = e.Provider,
                outcome = e.Outcome.ToString().ToLowerInvariant(),
                status_code = e.StatusCode,
                latency_ms = e.LatencyMs,
                policy_version = e.PolicyVersion,
                details = ParseJson(e.Details),
            }));
        }).RequireAuthorization(Permissions.AuditRead);

        return app;
    }

    private static JsonElement? ParseJson(string? json) =>
        json is null ? null : JsonDocument.Parse(json).RootElement.Clone();

    private static IResult Problem(int status, string code, string message) =>
        Results.Json(new { error = new { message, type = "invalid_request_error", code } }, statusCode: status);
}
