using Aegis.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aegis.Infrastructure.Persistence.Configurations;

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> builder)
    {
        builder.ToTable("tenants", t =>
            t.HasCheckConstraint("ck_tenants_slug_format", "slug ~ '^[a-z0-9][a-z0-9-]{0,63}$'"));

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();

        builder.Property(t => t.Slug).HasMaxLength(64);
        builder.HasIndex(t => t.Slug).IsUnique();

        builder.Property(t => t.Name).HasMaxLength(200);
        builder.Property(t => t.CreatedAt).HasDefaultValueSql("now()");
    }
}
