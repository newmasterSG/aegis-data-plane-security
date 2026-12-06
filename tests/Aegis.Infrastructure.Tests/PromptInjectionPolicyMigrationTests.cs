using System.Security.Cryptography;
using System.Text;
using Aegis.Contracts.Policy;
using Aegis.Infrastructure.Persistence;
using Aegis.Infrastructure.Persistence.Entities;
using Aegis.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Aegis.Infrastructure.Tests;

/// <summary>
/// Runs the policy data migration the way an upgrade does: a database at the previous migration, holding what the
/// first release bootstrapped, then <c>database update</c>. Each test gets its own database.
/// </summary>
public sealed class PromptInjectionPolicyMigrationTests(PostgresFixture postgres)
{
    private const string PreviousMigration = "20261203193748_LicenseAdministrator";
    private const string ThisMigration = "20261205174248_PromptInjectionPolicy";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string CurrentBundle =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Policies", "gateway.rego")).Replace("\r\n", "\n");

    /// <summary>The first release's policy: today's bundle without the rule this migration adds.</summary>
    private static readonly string OriginalBundle = RemoveInjectionRule(CurrentBundle);

    [Fact]
    public void Original_bundle_is_the_one_the_migration_recognizes()
    {
        Assert.Equal(PromptInjectionPolicy.OriginalBundleSha256, Sha256Hex(OriginalBundle));
    }

    [Fact]
    public async Task Untouched_bundle_is_upgraded_to_exactly_the_current_bundle_and_activated()
    {
        await using var db = await DatabaseAtPreviousMigrationAsync();
        await SeedAsync(db, (1, OriginalBundle, PolicyVersionStatus.Active));

        await MigrateAsync(db, ThisMigration);

        var versions = await db.PolicyVersions.AsNoTracking().OrderBy(p => p.Version).ToListAsync(Ct);
        Assert.Equal([PolicyVersionStatus.Archived, PolicyVersionStatus.Active], versions.Select(v => v.Status));

        var upgraded = versions[1];
        Assert.Equal(2, upgraded.Version);
        Assert.Equal(CurrentBundle, upgraded.Rego);
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(CurrentBundle)), upgraded.Sha256);
        Assert.Equal(("system", "system"), (upgraded.CreatedBy, upgraded.ActivatedBy));
        Assert.NotNull(upgraded.ActivatedAt);

        // And back.
        await MigrateAsync(db, PreviousMigration);
        var restored = Assert.Single(await db.PolicyVersions.AsNoTracking().ToListAsync(Ct));
        Assert.Equal((1, PolicyVersionStatus.Active), (restored.Version, restored.Status));
    }

    [Fact]
    public async Task Customized_policy_stays_active_and_gets_a_draft_with_the_rule()
    {
        var custom = OriginalBundle.Replace("\"CRYPTO\",", "\"CRYPTO\",\n\t\"IBAN_CODE\",", StringComparison.Ordinal);
        await using var db = await DatabaseAtPreviousMigrationAsync();
        await SeedAsync(db, (1, OriginalBundle, PolicyVersionStatus.Archived), (2, custom, PolicyVersionStatus.Active));

        await MigrateAsync(db, ThisMigration);

        var versions = await db.PolicyVersions.AsNoTracking().OrderBy(p => p.Version).ToListAsync(Ct);
        Assert.Equal(PolicyVersionStatus.Active, versions[1].Status);
        Assert.Equal(custom, versions[1].Rego);

        var draft = versions[2];
        Assert.Equal((3, PolicyVersionStatus.Draft), (draft.Version, draft.Status));
        Assert.StartsWith(custom.TrimEnd('\n'), draft.Rego, StringComparison.Ordinal);
        Assert.Contains("f.category == \"prompt_injection\"", draft.Rego, StringComparison.Ordinal);
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(draft.Rego)), draft.Sha256);

        await MigrateAsync(db, PreviousMigration);
        Assert.Equal(2, await db.PolicyVersions.CountAsync(Ct));
    }

    [Fact]
    public async Task Policy_that_already_judges_injection_is_left_alone()
    {
        await using var db = await DatabaseAtPreviousMigrationAsync();
        await SeedAsync(db, (1, CurrentBundle, PolicyVersionStatus.Active));

        await MigrateAsync(db, ThisMigration);

        Assert.Equal(1, await db.PolicyVersions.CountAsync(Ct));
    }

    [Fact]
    public async Task Fresh_database_is_left_for_the_bootstrap()
    {
        await using var db = await DatabaseAtPreviousMigrationAsync();

        await MigrateAsync(db, ThisMigration);

        Assert.Equal(0, await db.PolicyVersions.CountAsync(Ct));
    }

    private async Task<AegisDbContext> DatabaseAtPreviousMigrationAsync()
    {
        var name = "pi_migration_" + Guid.NewGuid().ToString("N");
        await using (var connection = new NpgsqlConnection(postgres.ConnectionString))
        {
            await connection.OpenAsync(Ct);
            await using var create = new NpgsqlCommand($"CREATE DATABASE {name}", connection);
            await create.ExecuteNonQueryAsync(Ct);
        }

        var builder = new DbContextOptionsBuilder<AegisDbContext>();
        AegisDbContext.Configure(builder, new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = name }.ConnectionString);
        var db = new AegisDbContext(builder.Options);
        await MigrateAsync(db, PreviousMigration);
        return db;
    }

    private static Task MigrateAsync(AegisDbContext db, string target) =>
        db.GetService<IMigrator>().MigrateAsync(target, Ct);

    private static async Task SeedAsync(AegisDbContext db, params (int Version, string Rego, PolicyVersionStatus Status)[] rows)
    {
        foreach (var (version, rego, status) in rows)
        {
            db.PolicyVersions.Add(new PolicyVersion
            {
                Version = version,
                Rego = rego,
                Sha256 = SHA256.HashData(Encoding.UTF8.GetBytes(rego)),
                Status = status,
                Notes = "seed",
                CreatedBy = "system",
                ActivatedBy = status == PolicyVersionStatus.Draft ? null : "system",
                ActivatedAt = status == PolicyVersionStatus.Draft ? null : DateTimeOffset.UtcNow,
            });
        }

        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
    }

    private static string RemoveInjectionRule(string bundle)
    {
        const string start = "# Requests only: an answer that discusses or quotes an injection";
        const string end = "f.category == \"prompt_injection\"\n}\n\n";
        var from = bundle.IndexOf(start, StringComparison.Ordinal);
        var to = bundle.IndexOf(end, from, StringComparison.Ordinal) + end.Length;
        return bundle.Remove(from, to - from);
    }

    private static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
