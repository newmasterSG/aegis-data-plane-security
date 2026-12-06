using Aegis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Aegis.Infrastructure.Tests.PostgresFixture))]

namespace Aegis.Infrastructure.Tests;

/// <summary>
/// One disposable PostgreSQL 17 container per test run, migrated with the real EF migrations.
/// Never touches a developer's shared database. Requires Docker.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public AegisDbContext CreateContext()
    {
        var builder = new DbContextOptionsBuilder<AegisDbContext>();
        AegisDbContext.Configure(builder, ConnectionString);
        return new AegisDbContext(builder.Options);
    }

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
