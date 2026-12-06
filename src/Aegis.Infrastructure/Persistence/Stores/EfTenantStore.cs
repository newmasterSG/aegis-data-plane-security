using Aegis.Contracts.Gateway;
using Microsoft.EntityFrameworkCore;

namespace Aegis.Infrastructure.Persistence.Stores;

internal sealed class EfTenantStore(AegisDbContext db) : ITenantStore
{
    public Task<TenantInfo?> FindBySlugAsync(string slug, CancellationToken cancellationToken = default) =>
        db.Tenants
            .AsNoTracking()
            .Where(t => t.Slug == slug)
            .Select(t => new TenantInfo(t.Id, t.Slug, t.IsActive))
            .SingleOrDefaultAsync(cancellationToken);
}
