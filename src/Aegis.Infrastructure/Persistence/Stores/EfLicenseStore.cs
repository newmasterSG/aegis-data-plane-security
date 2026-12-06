using Aegis.Contracts.Licensing;
using Microsoft.EntityFrameworkCore;

namespace Aegis.Infrastructure.Persistence.Stores;

internal sealed class EfLicenseStore(AegisDbContext db, TimeProvider timeProvider) : ILicenseStore
{
    public async Task<StoredLicense> GetAsync(CancellationToken cancellationToken = default)
    {
        if (await ReadAsync(cancellationToken) is { } existing)
        {
            return existing;
        }

        // Replicas starting together race here; the first insert wins and everyone reads that row.
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO license_state (id, deployment_id, updated_at) VALUES (1, {Guid.NewGuid()}, {timeProvider.GetUtcNow()}) ON CONFLICT (id) DO NOTHING",
            cancellationToken);
        return (await ReadAsync(cancellationToken))!;
    }

    public async Task SaveTokenAsync(string? token, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        await GetAsync(cancellationToken);
        await db.LicenseState.ExecuteUpdateAsync(s => s
            .SetProperty(l => l.Token, token)
            .SetProperty(l => l.UpdatedAt, now), cancellationToken);
    }

    public async Task<string> ClaimAdministratorAsync(string administrator, CancellationToken cancellationToken = default)
    {
        await GetAsync(cancellationToken);

        // Conditional update: of two concurrent claims, only one finds the seat free.
        await db.LicenseState.Where(l => l.Administrator == null)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Administrator, administrator), cancellationToken);
        return (await db.LicenseState.Select(l => l.Administrator).SingleAsync(cancellationToken))!;
    }

    public Task ResetAdministratorAsync(CancellationToken cancellationToken = default) =>
        db.LicenseState.ExecuteUpdateAsync(s => s.SetProperty(l => l.Administrator, (string?)null), cancellationToken);

    private Task<StoredLicense?> ReadAsync(CancellationToken cancellationToken) =>
        db.LicenseState.AsNoTracking()
            .Select(l => new StoredLicense(l.DeploymentId, l.Token))
            .SingleOrDefaultAsync(cancellationToken);
}
