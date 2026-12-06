using Aegis.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aegis.Infrastructure.Persistence.Configurations;

internal sealed class ModelRouteConfiguration : IEntityTypeConfiguration<ModelRoute>
{
    public void Configure(EntityTypeBuilder<ModelRoute> builder)
    {
        builder.ToTable("model_routes");

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();

        builder.HasOne(r => r.Tenant)
            .WithMany(t => t.ModelRoutes)
            .HasForeignKey(r => r.TenantId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(r => r.Alias).HasMaxLength(128);
        builder.Property(r => r.Provider).HasMaxLength(32);
        builder.Property(r => r.ProviderModel).HasMaxLength(256);
        builder.Property(r => r.CreatedAt).HasDefaultValueSql("now()");

        // One global route per alias (tenant_id IS NULL) and one per tenant. NULLS NOT DISTINCT (PostgreSQL 15+)
        // makes two global routes with the same alias collide instead of both being allowed.
        builder.HasIndex(r => new { r.TenantId, r.Alias })
            .IsUnique()
            .AreNullsDistinct(false);
    }
}
