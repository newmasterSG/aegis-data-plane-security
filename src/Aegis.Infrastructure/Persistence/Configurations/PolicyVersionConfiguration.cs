using Aegis.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aegis.Infrastructure.Persistence.Configurations;

internal sealed class PolicyVersionConfiguration : IEntityTypeConfiguration<PolicyVersion>
{
    public void Configure(EntityTypeBuilder<PolicyVersion> builder)
    {
        builder.ToTable("policy_versions", t =>
        {
            t.HasCheckConstraint("ck_policy_versions_version_positive", "version > 0");
            t.HasCheckConstraint("ck_policy_versions_sha256_length", "octet_length(sha256) = 32");
        });

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.HasIndex(p => p.Version).IsUnique();
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(p => p.Sha256).HasMaxLength(32);
        builder.Property(p => p.Notes).HasMaxLength(2000);
        builder.Property(p => p.CreatedBy).HasMaxLength(256);
        builder.Property(p => p.ActivatedBy).HasMaxLength(256);
        builder.Property(p => p.CreatedAt).HasDefaultValueSql("now()");

        // The database itself guarantees a single active policy, whatever the application does.
        builder.HasIndex(p => p.Status)
            .IsUnique()
            .HasFilter("status = 'Active'")
            .HasDatabaseName("ux_policy_versions_single_active");
    }
}
