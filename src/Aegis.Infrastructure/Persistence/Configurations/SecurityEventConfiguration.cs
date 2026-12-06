using Aegis.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aegis.Infrastructure.Persistence.Configurations;

internal sealed class SecurityEventConfiguration : IEntityTypeConfiguration<SecurityEventEntry>
{
    public void Configure(EntityTypeBuilder<SecurityEventEntry> builder)
    {
        builder.ToTable("security_events", t =>
            t.HasCheckConstraint("ck_security_events_details_is_object", "details IS NULL OR jsonb_typeof(details) = 'object'"));

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();

        builder.Property(e => e.OccurredAt).HasDefaultValueSql("now()");
        builder.Property(e => e.EventType).HasMaxLength(64);
        builder.Property(e => e.Severity).HasConversion<string>().HasMaxLength(16);
        builder.Property(e => e.PrincipalType).HasMaxLength(16);
        builder.Property(e => e.Subject).HasMaxLength(256);
        builder.Property(e => e.SourceIp).HasMaxLength(64);
        builder.Property(e => e.UserAgent).HasMaxLength(512);
        builder.Property(e => e.RequestId).HasMaxLength(128);
        builder.Property(e => e.Details).HasColumnType("jsonb");

        builder.HasIndex(e => e.OccurredAt).HasMethod("brin");
        builder.HasIndex(e => new { e.EventType, e.OccurredAt }).IsDescending(false, true);
        builder.HasIndex(e => new { e.TenantId, e.OccurredAt }).IsDescending(false, true);
    }
}
