using System.Text.Json;
using Aegis.Contracts.Audit;
using Aegis.Infrastructure.Persistence.Entities;

namespace Aegis.Infrastructure.Persistence.Stores;

/// <summary>Appends audit records to <c>audit_events</c>. Uses its own short-lived context so request-scoped
/// tracking state can never leak into (or block) the audit insert.</summary>
internal sealed class EfAuditSink(Microsoft.EntityFrameworkCore.IDbContextFactory<AegisDbContext> contextFactory) : IAuditSink
{
    private static readonly JsonSerializerOptions DetailsJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DictionaryKeyPolicy = null, // keep entity type keys like EMAIL_ADDRESS as-is
    };

    public async Task WriteAsync(AuditRecord record, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        db.AuditEvents.Add(new AuditEvent
        {
            OccurredAt = record.OccurredAt,
            RequestId = record.RequestId,
            TenantId = record.TenantId,
            ApiKeyId = record.ApiKeyId,
            PrincipalType = record.PrincipalType,
            PrincipalSubject = record.PrincipalSubject,
            PolicyVersion = record.PolicyVersion,
            ModelAlias = record.ModelAlias,
            Provider = record.Provider,
            ProviderModel = record.ProviderModel,
            Outcome = record.Outcome,
            StatusCode = record.StatusCode,
            LatencyMs = record.LatencyMs,
            PromptTokens = record.PromptTokens,
            CompletionTokens = record.CompletionTokens,
            PromptSha256 = record.PromptSha256,
            Details = record.Details is { Count: > 0 } details ? JsonSerializer.Serialize(details, DetailsJson) : null,
        });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
