using Aegis.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aegis.Infrastructure.Persistence.Configurations;

internal sealed class LicenseStateConfiguration : IEntityTypeConfiguration<LicenseState>
{
    public void Configure(EntityTypeBuilder<LicenseState> builder)
    {
        builder.ToTable("license_state", t => t.HasCheckConstraint("ck_license_state_singleton", "id = 1"));

        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Token).HasMaxLength(16 * 1024);
        builder.Property(l => l.Administrator).HasMaxLength(256);
        builder.Property(l => l.UpdatedAt).HasDefaultValueSql("now()");
    }
}
