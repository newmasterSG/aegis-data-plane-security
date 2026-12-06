using Aegis.Contracts.Gateway;
using Microsoft.EntityFrameworkCore;

namespace Aegis.Infrastructure.Persistence.Stores;

internal sealed class EfModelRouteStore(AegisDbContext db) : IModelRouteStore
{
    public Task<ModelRouteTarget?> ResolveAsync(Guid tenantId, string alias, CancellationToken cancellationToken = default) =>
        db.ModelRoutes
            .AsNoTracking()
            .Where(r => r.Alias == alias && r.IsEnabled && (r.TenantId == tenantId || r.TenantId == null))
            .OrderBy(r => r.TenantId == null) // false (tenant-specific) sorts first
            .Select(r => new ModelRouteTarget(r.Alias, r.Provider, r.ProviderModel))
            .FirstOrDefaultAsync(cancellationToken);
}
