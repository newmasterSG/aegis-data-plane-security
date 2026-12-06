using System.Security.Cryptography;
using System.Text.Json;
using Aegis.Contracts.Audit;
using Aegis.Infrastructure.Persistence;
using Aegis.Infrastructure.Persistence.Entities;
using Aegis.Infrastructure.Persistence.Stores;
using Microsoft.EntityFrameworkCore;

namespace Aegis.Infrastructure.Tests;

public sealed class StoreTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string UniqueSlug() => $"s-{Guid.NewGuid():N}"[..20];

    private sealed class FixtureContextFactory(PostgresFixture fixture) : IDbContextFactory<AegisDbContext>
    {
        public AegisDbContext CreateDbContext() => fixture.CreateContext();
    }

    [Fact]
    public async Task Api_key_store_finds_identity_by_hash_with_tenant_and_scopes()
    {
        var hash = RandomNumberGenerator.GetBytes(32);
        var tenant = new Tenant { Slug = UniqueSlug(), Name = "Store", IsActive = false };
        var key = new ApiKey { Name = "k", KeyPrefix = "aeg_store", KeyHash = hash, Scopes = ["chat:invoke", "pii:allow"] };
        tenant.ApiKeys.Add(key);

        await using (var db = postgres.CreateContext())
        {
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync(Ct);
        }

        await using var context = postgres.CreateContext();
        var store = new EfApiKeyStore(context);

        var identity = await store.FindByHashAsync(hash, Ct);

        Assert.NotNull(identity);
        Assert.Equal(key.Id, identity.ApiKeyId);
        Assert.Equal(tenant.Id, identity.TenantId);
        Assert.Equal(tenant.Slug, identity.TenantSlug);
        Assert.False(identity.TenantIsActive);
        Assert.Equal(["chat:invoke", "pii:allow"], identity.Scopes);
        Assert.Null(await store.FindByHashAsync(RandomNumberGenerator.GetBytes(32), Ct));
    }

    [Fact]
    public async Task Route_store_prefers_tenant_route_falls_back_to_global_and_ignores_disabled()
    {
        var alias = $"r-{Guid.NewGuid():N}";
        var disabledAlias = $"d-{Guid.NewGuid():N}";
        var tenant = new Tenant { Slug = UniqueSlug(), Name = "Routes" };
        var other = new Tenant { Slug = UniqueSlug(), Name = "Other" };

        await using (var db = postgres.CreateContext())
        {
            db.Tenants.AddRange(tenant, other);
            db.ModelRoutes.Add(new ModelRoute { Alias = alias, Provider = "ollama", ProviderModel = "llama3.2:1b" });
            db.ModelRoutes.Add(new ModelRoute { TenantId = tenant.Id, Alias = alias, Provider = "vllm", ProviderModel = "qwen" });
            db.ModelRoutes.Add(new ModelRoute { Alias = disabledAlias, Provider = "ollama", ProviderModel = "x", IsEnabled = false });
            await db.SaveChangesAsync(Ct);
        }

        await using var context = postgres.CreateContext();
        var store = new EfModelRouteStore(context);

        Assert.Equal("vllm", (await store.ResolveAsync(tenant.Id, alias, Ct))?.Provider);
        Assert.Equal("ollama", (await store.ResolveAsync(other.Id, alias, Ct))?.Provider);
        Assert.Null(await store.ResolveAsync(tenant.Id, disabledAlias, Ct));
        Assert.Null(await store.ResolveAsync(tenant.Id, "no-such-model", Ct));
    }

    [Fact]
    public async Task Audit_sink_persists_record_with_details_as_jsonb_object()
    {
        var requestId = $"req-{Guid.NewGuid():N}";
        var sink = new EfAuditSink(new FixtureContextFactory(postgres));

        await sink.WriteAsync(new AuditRecord
        {
            RequestId = requestId,
            OccurredAt = DateTimeOffset.UtcNow,
            Outcome = AuditOutcome.Allowed,
            StatusCode = 200,
            Details = new Dictionary<string, object?>
            {
                ["request_action"] = "redact",
                ["request_findings"] = new Dictionary<string, int> { ["EMAIL_ADDRESS"] = 2 },
            },
        }, Ct);

        await using var db = postgres.CreateContext();
        var stored = await db.AuditEvents.SingleAsync(e => e.RequestId == requestId, Ct);
        Assert.Equal(AuditOutcome.Allowed, stored.Outcome);

        using var details = JsonDocument.Parse(stored.Details!);
        Assert.Equal("redact", details.RootElement.GetProperty("request_action").GetString());
        Assert.Equal(2, details.RootElement.GetProperty("request_findings").GetProperty("EMAIL_ADDRESS").GetInt32());
    }
}
