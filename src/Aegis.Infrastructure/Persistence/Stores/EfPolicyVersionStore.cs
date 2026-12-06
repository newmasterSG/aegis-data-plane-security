using System.Security.Cryptography;
using System.Text;
using Aegis.Contracts.Policy;
using Aegis.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aegis.Infrastructure.Persistence.Stores;

internal sealed class EfPolicyVersionStore(AegisDbContext db, TimeProvider timeProvider) : IPolicyVersionStore
{
    public async Task<IReadOnlyList<PolicyVersionInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        (await db.PolicyVersions.AsNoTracking().OrderByDescending(p => p.Version).ToListAsync(cancellationToken))
            .Select(ToInfo)
            .ToList();

    public async Task<PolicyVersionDocument?> GetAsync(int version, CancellationToken cancellationToken = default) =>
        ToDocument(await db.PolicyVersions.AsNoTracking().SingleOrDefaultAsync(p => p.Version == version, cancellationToken));

    public async Task<PolicyVersionDocument?> GetActiveAsync(CancellationToken cancellationToken = default) =>
        ToDocument(await db.PolicyVersions.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Status == PolicyVersionStatus.Active, cancellationToken));

    public async Task<PolicyVersionInfo> CreateDraftAsync(string rego, string? notes, string createdBy, CancellationToken cancellationToken = default)
    {
        // Version numbers come from MAX+1; the unique index turns a concurrent collision into a retry.
        for (var attempt = 1; ; attempt++)
        {
            var next = (await db.PolicyVersions.MaxAsync(p => (int?)p.Version, cancellationToken) ?? 0) + 1;
            var entity = new PolicyVersion
            {
                Version = next,
                Rego = rego,
                Sha256 = SHA256.HashData(Encoding.UTF8.GetBytes(rego)),
                Status = PolicyVersionStatus.Draft,
                Notes = notes,
                CreatedBy = createdBy,
            };

            db.PolicyVersions.Add(entity);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return ToInfo(entity);
            }
            catch (DbUpdateException ex) when (attempt < 5 && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.Entry(entity).State = EntityState.Detached;
            }
        }
    }

    public async Task<PolicyVersionInfo> MarkActiveAsync(int version, string activatedBy, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var strategy = db.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async ct =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // Archive first: the partial unique index allows only one Active row at any instant.
            await db.PolicyVersions
                .Where(p => p.Status == PolicyVersionStatus.Active && p.Version != version)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PolicyVersionStatus.Archived), ct);

            var updated = await db.PolicyVersions
                .Where(p => p.Version == version)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.Status, PolicyVersionStatus.Active)
                    .SetProperty(p => p.ActivatedBy, activatedBy)
                    .SetProperty(p => p.ActivatedAt, now), ct);

            if (updated != 1)
            {
                throw new InvalidOperationException($"Policy version {version} does not exist.");
            }

            await tx.CommitAsync(ct);
        }, cancellationToken);

        var entity = await db.PolicyVersions.AsNoTracking().SingleAsync(p => p.Version == version, cancellationToken);
        return ToInfo(entity);
    }

    private static PolicyVersionDocument? ToDocument(PolicyVersion? entity) =>
        entity is null ? null : new PolicyVersionDocument(ToInfo(entity), entity.Rego);

    private static PolicyVersionInfo ToInfo(PolicyVersion p) =>
        new(p.Id, p.Version, p.Status, Convert.ToHexStringLower(p.Sha256), p.Notes, p.CreatedBy, p.CreatedAt, p.ActivatedBy, p.ActivatedAt);
}
