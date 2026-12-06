using System.Security.Cryptography;
using System.Text;
using Aegis.Contracts.Audit;
using Aegis.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aegis.Infrastructure.Tests;

public sealed class PersistenceTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Tests share one database, so every row gets unique identifying values.
    private static string UniqueSlug() => $"t-{Guid.NewGuid():N}"[..20];

    private static byte[] RandomHash() => RandomNumberGenerator.GetBytes(ApiKey.KeyHashLength);

    private static async Task<PostgresException> AssertDbRejects(Func<Task> act)
    {
        var ex = await Assert.ThrowsAsync<DbUpdateException>(act);
        return Assert.IsType<PostgresException>(ex.InnerException);
    }

    [Fact]
    public async Task Migrations_are_applied_and_model_has_no_unmigrated_changes()
    {
        await using var db = postgres.CreateContext();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
        Assert.False(db.Database.HasPendingModelChanges(),
            "The EF model differs from the latest migration. Run 'dotnet ef migrations add <Name>'.");
    }

    [Fact]
    public async Task Tenant_with_api_key_round_trips_and_database_sets_timestamps()
    {
        var hash = RandomHash();
        var tenant = new Tenant { Slug = UniqueSlug(), Name = "Acme Finance", IsActive = false };
        tenant.ApiKeys.Add(new ApiKey
        {
            Name = "support-bot",
            KeyPrefix = "aeg_3f9a",
            KeyHash = hash,
            Scopes = ["chat:invoke", "models:list"],
        });

        await using (var db = postgres.CreateContext())
        {
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync(Ct);
        }

        await using (var db = postgres.CreateContext())
        {
            var loaded = await db.Tenants.Include(t => t.ApiKeys).SingleAsync(t => t.Id == tenant.Id, Ct);

            Assert.Equal(7, loaded.Id.Version); // UUIDv7: time-ordered keys
            Assert.False(loaded.IsActive);       // an explicit false must not be replaced by a default
            Assert.True(loaded.CreatedAt > DateTimeOffset.UtcNow.AddMinutes(-5));

            var key = Assert.Single(loaded.ApiKeys);
            Assert.Equal(hash, key.KeyHash);
            Assert.Equal(["chat:invoke", "models:list"], key.Scopes);
            Assert.Null(key.RevokedAt);
            Assert.NotEqual(default, key.CreatedAt);
        }
    }

    [Fact]
    public async Task Duplicate_tenant_slug_is_rejected()
    {
        var slug = UniqueSlug();
        await using var db = postgres.CreateContext();
        db.Tenants.Add(new Tenant { Slug = slug, Name = "One" });
        await db.SaveChangesAsync(Ct);

        await using var db2 = postgres.CreateContext();
        db2.Tenants.Add(new Tenant { Slug = slug, Name = "Two" });

        var pg = await AssertDbRejects(() => db2.SaveChangesAsync(Ct));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, pg.SqlState);
    }

    [Fact]
    public async Task Malformed_tenant_slug_is_rejected()
    {
        await using var db = postgres.CreateContext();
        db.Tenants.Add(new Tenant { Slug = "Not A Slug", Name = "Bad" });

        var pg = await AssertDbRejects(() => db.SaveChangesAsync(Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, pg.SqlState);
        Assert.Equal("ck_tenants_slug_format", pg.ConstraintName);
    }

    [Fact]
    public async Task Api_key_hash_must_be_unique_and_exactly_32_bytes()
    {
        var hash = RandomHash();
        var tenant = new Tenant { Slug = UniqueSlug(), Name = "Keys" };
        tenant.ApiKeys.Add(new ApiKey { Name = "a", KeyPrefix = "aeg_a", KeyHash = hash });

        await using (var db = postgres.CreateContext())
        {
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync(Ct);
        }

        await using (var db = postgres.CreateContext())
        {
            db.ApiKeys.Add(new ApiKey { TenantId = tenant.Id, Name = "dup", KeyPrefix = "aeg_b", KeyHash = hash });
            var pg = await AssertDbRejects(() => db.SaveChangesAsync(Ct));
            Assert.Equal(PostgresErrorCodes.UniqueViolation, pg.SqlState);
        }

        await using (var db = postgres.CreateContext())
        {
            db.ApiKeys.Add(new ApiKey { TenantId = tenant.Id, Name = "short", KeyPrefix = "aeg_c", KeyHash = [1, 2, 3] });
            var pg = await AssertDbRejects(() => db.SaveChangesAsync(Ct));
            Assert.Equal("ck_api_keys_key_hash_length", pg.ConstraintName);
        }
    }

    [Fact]
    public async Task Global_route_alias_is_unique_but_a_tenant_may_override_it()
    {
        var alias = $"chat-{Guid.NewGuid():N}";
        var tenant = new Tenant { Slug = UniqueSlug(), Name = "Routes" };

        await using (var db = postgres.CreateContext())
        {
            db.Tenants.Add(tenant);
            db.ModelRoutes.Add(new ModelRoute { Alias = alias, Provider = "ollama", ProviderModel = "llama3.2:1b" });
            db.ModelRoutes.Add(new ModelRoute
            {
                TenantId = tenant.Id, Alias = alias, Provider = "vllm", ProviderModel = "Qwen/Qwen2.5-1.5B-Instruct",
            });
            await db.SaveChangesAsync(Ct);
        }

        // A second *global* route with the same alias must collide: NULL tenant ids are not distinct.
        await using (var db = postgres.CreateContext())
        {
            db.ModelRoutes.Add(new ModelRoute { Alias = alias, Provider = "ollama", ProviderModel = "qwen2.5:0.5b" });
            var pg = await AssertDbRejects(() => db.SaveChangesAsync(Ct));
            Assert.Equal(PostgresErrorCodes.UniqueViolation, pg.SqlState);
        }

        await using (var db = postgres.CreateContext())
        {
            var routes = await db.ModelRoutes.Where(r => r.Alias == alias).ToListAsync(Ct);
            Assert.Equal(2, routes.Count);
            Assert.Contains(routes, r => r.TenantId is null && r.Provider == "ollama");
            Assert.Contains(routes, r => r.TenantId == tenant.Id && r.Provider == "vllm");
        }
    }

    [Fact]
    public async Task Audit_event_round_trips_with_jsonb_details_and_string_outcome()
    {
        var promptHash = SHA256.HashData(Encoding.UTF8.GetBytes("What is our Q3 revenue?"));
        var audit = new AuditEvent
        {
            RequestId = $"req-{Guid.NewGuid():N}",
            TenantId = Guid.CreateVersion7(), // not a FK: audit rows outlive tenants
            ModelAlias = "chat-default",
            Provider = "ollama",
            ProviderModel = "llama3.2:1b",
            Outcome = AuditOutcome.Blocked,
            StatusCode = 403,
            LatencyMs = 12,
            PromptSha256 = promptHash,
            Details = """{"findings":[{"type":"pii.email","count":2}],"policy":"no-pii-to-cloud"}""",
        };

        await using (var db = postgres.CreateContext())
        {
            db.AuditEvents.Add(audit);
            await db.SaveChangesAsync(Ct);
        }

        await using (var db = postgres.CreateContext())
        {
            var loaded = await db.AuditEvents.SingleAsync(e => e.Id == audit.Id, Ct);
            Assert.Equal(AuditOutcome.Blocked, loaded.Outcome);
            Assert.Equal(promptHash, loaded.PromptSha256);
            Assert.True(loaded.OccurredAt > DateTimeOffset.UtcNow.AddMinutes(-5)); // database default now()

            var outcome = await db.Database
                .SqlQuery<string>($"SELECT outcome AS \"Value\" FROM audit_events WHERE id = {audit.Id}")
                .SingleAsync(Ct);
            Assert.Equal("Blocked", outcome); // readable in SQL, not a magic integer

            var policy = await db.Database
                .SqlQuery<string>($"SELECT details->>'policy' AS \"Value\" FROM audit_events WHERE id = {audit.Id}")
                .SingleAsync(Ct);
            Assert.Equal("no-pii-to-cloud", policy); // stored as real jsonb, queryable
        }
    }

    [Fact]
    public async Task Audit_details_must_be_a_json_object()
    {
        await using var db = postgres.CreateContext();
        db.AuditEvents.Add(new AuditEvent { RequestId = "req-bad-details", Outcome = AuditOutcome.Error, Details = "[1,2,3]" });

        var pg = await AssertDbRejects(() => db.SaveChangesAsync(Ct));
        Assert.Equal("ck_audit_events_details_is_object", pg.ConstraintName);
    }
}
