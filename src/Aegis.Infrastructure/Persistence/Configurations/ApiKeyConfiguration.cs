using Aegis.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aegis.Infrastructure.Persistence.Configurations;

internal sealed class ApiKeyConfiguration : IEntityTypeConfiguration<ApiKey>
{
    public void Configure(EntityTypeBuilder<ApiKey> builder)
    {
        builder.ToTable("api_keys", t =>
            t.HasCheckConstraint("ck_api_keys_key_hash_length", $"octet_length(key_hash) = {ApiKey.KeyHashLength}"));

        builder.HasKey(k => k.Id);
        builder.Property(k => k.Id).ValueGeneratedNever();

        builder.HasOne(k => k.Tenant)
            .WithMany(t => t.ApiKeys)
            .HasForeignKey(k => k.TenantId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(k => k.Name).HasMaxLength(200);

        builder.Property(k => k.KeyPrefix).HasMaxLength(16);
        builder.HasIndex(k => k.KeyPrefix);

        builder.Property(k => k.KeyHash).HasMaxLength(ApiKey.KeyHashLength);
        builder.HasIndex(k => k.KeyHash).IsUnique();

        builder.Property(k => k.Scopes).HasDefaultValueSql("'{}'::text[]");
        builder.Property(k => k.CreatedAt).HasDefaultValueSql("now()");
    }
}
