using Aegis.Infrastructure.Persistence.Stores;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aegis.Infrastructure.Tests;

public sealed class LicenseStoreTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Deployment_id_is_created_once_and_the_token_round_trips()
    {
        // Replicas starting at the same time must agree on one deployment id.
        var ids = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var db = postgres.CreateContext();
            return (await new EfLicenseStore(db, TimeProvider.System).GetAsync(Ct)).DeploymentId;
        }));
        var id = Assert.Single(ids.Distinct());
        Assert.NotEqual(Guid.Empty, id);

        await using var context = postgres.CreateContext();
        var store = new EfLicenseStore(context, TimeProvider.System);
        await store.SaveTokenAsync("a.b.c", Ct);
        var stored = await store.GetAsync(Ct);
        Assert.Equal((id, "a.b.c"), (stored.DeploymentId, stored.Token));

        await store.SaveTokenAsync(null, Ct);
        Assert.Null((await store.GetAsync(Ct)).Token);

        // Concurrent claims of the administrator seat: everyone sees the same single winner.
        var holders = await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
        {
            await using var db = postgres.CreateContext();
            return await new EfLicenseStore(db, TimeProvider.System).ClaimAdministratorAsync($"user:{i}", Ct);
        }));
        Assert.Single(holders.Distinct());
        await store.ResetAdministratorAsync(Ct);
        Assert.Equal("user:new", await store.ClaimAdministratorAsync("user:new", Ct));

        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            context.Database.ExecuteSqlRawAsync("INSERT INTO license_state (id, deployment_id) VALUES (2, gen_random_uuid())", Ct));
        Assert.Equal("ck_license_state_singleton", ex.ConstraintName);
    }
}
