using Aegis.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aegis.Infrastructure.Persistence.Configurations;

internal sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> builder)
    {
        builder.ToTable("audit_events", t =>
        {
            t.HasCheckConstraint("ck_audit_events_prompt_sha256_length",
                $"prompt_sha256 IS NULL OR octet_length(prompt_sha256) = {AuditEvent.PromptHashLength}");
            t.HasCheckConstraint("ck_audit_events_details_is_object",
                "details IS NULL OR jsonb_typeof(details) = 'object'");
        });

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();

        builder.Property(e => e.OccurredAt).HasDefaultValueSql("now()");
        builder.Property(e => e.RequestId).HasMaxLength(128);
        builder.Property(e => e.PrincipalType).HasMaxLength(16);
        builder.Property(e => e.PrincipalSubject).HasMaxLength(256);
        builder.Property(e => e.ModelAlias).HasMaxLength(128);
        builder.Property(e => e.Provider).HasMaxLength(32);
        builder.Property(e => e.ProviderModel).HasMaxLength(256);
        builder.Property(e => e.Outcome).HasConversion<string>().HasMaxLength(16);
        builder.Property(e => e.PromptSha256).HasMaxLength(AuditEvent.PromptHashLength);
        builder.Property(e => e.Details).HasColumnType("jsonb");

        // Per-tenant timelines ("latest events for tenant X").
        builder.HasIndex(e => new { e.TenantId, e.OccurredAt }).IsDescending(false, true);

        // Append-only and inserted in time order: BRIN stays tiny and serves global time-range scans.
        builder.HasIndex(e => e.OccurredAt).HasMethod("brin");

        builder.HasIndex(e => e.RequestId);
    }
}
