using Aegis.Contracts.Gateway;
using Microsoft.EntityFrameworkCore;

namespace Aegis.Infrastructure.Persistence.Stores;

internal sealed class EfApiKeyStore(AegisDbContext db) : IApiKeyStore
{
    public Task<ApiKeyIdentity?> FindByHashAsync(byte[] keyHash, CancellationToken cancellationToken = default) =>
        db.ApiKeys
            .AsNoTracking()
            .Where(k => k.KeyHash == keyHash)
            .Select(k => new ApiKeyIdentity(
                k.Id,
                k.TenantId,
                k.Tenant!.Slug,
                k.Tenant.IsActive,
                k.Scopes,
                k.ExpiresAt,
                k.RevokedAt))
            .SingleOrDefaultAsync(cancellationToken);
}
