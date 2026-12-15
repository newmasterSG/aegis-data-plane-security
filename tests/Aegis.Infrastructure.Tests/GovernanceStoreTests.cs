using Aegis.Contracts.Policy;
using Aegis.Contracts.Security;
using Aegis.Infrastructure.Persistence;
using Aegis.Infrastructure.Persistence.Entities;
using Aegis.Infrastructure.Persistence.Stores;
using Aegis.Infrastructure.SecurityEvents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Aegis.Infrastructure.Tests;

/// <summary>Policy versions and security events against real PostgreSQL. Policy tests run in one class (shared table).</summary>
public sealed class GovernanceStoreTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class FixtureContextFactory(PostgresFixture fixture) : IDbContextFactory<AegisDbContext>
    {
        public AegisDbContext CreateDbContext() => fixture.CreateContext();
    }

    [Fact]
    public async Task Policy_versions_number_sequentially_and_only_one_is_ever_active()
    {
        await using var db = postgres.CreateContext();
        await db.PolicyVersions.ExecuteDeleteAsync(Ct);
        var store = new EfPolicyVersionStore(db, TimeProvider.System);

        var v1 = await store.CreateDraftAsync("package aegis.gateway\n# one", "first", "user:alice", Ct);
        var v2 = await store.CreateDraftAsync("package aegis.gateway\n# two", null, "user:alice", Ct);
        Assert.Equal((1, 2), (v1.Version, v2.Version));
        Assert.Equal(64, v1.Sha256Hex.Length);

        await store.MarkActiveAsync(1, "user:alice", Ct);
        var active = await store.MarkActiveAsync(2, "user:bob", Ct);

        Assert.Equal(PolicyVersionStatus.Active, active.Status);
        Assert.Equal("user:bob", active.ActivatedBy);
        Assert.Equal(2, (await store.GetActiveAsync(Ct))!.Info.Version);
        Assert.Equal(PolicyVersionStatus.Archived, (await store.GetAsync(1, Ct))!.Info.Status);
        Assert.Equal([2, 1], (await store.ListAsync(Ct)).Select(v => v.Version));

        // The partial unique index is the last line of defence against two active policies.
        await using var raw = postgres.CreateContext();
        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            raw.Database.ExecuteSqlRawAsync("UPDATE policy_versions SET status = 'Active' WHERE version = 1", Ct));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, ex.SqlState);
        Assert.Equal("ux_policy_versions_single_active", ex.ConstraintName);
    }

    [Fact]
    public async Task Security_events_are_persisted_by_the_background_writer_and_flushed_on_stop()
    {
        var marker = $"req-{Guid.NewGuid():N}";
        var sink = new ChannelSecurityEventSink(NullLogger<ChannelSecurityEventSink>.Instance);
        var writer = new SecurityEventWriter(sink, new FixtureContextFactory(postgres), NullLogger<SecurityEventWriter>.Instance);

        await writer.StartAsync(Ct);
        for (var i = 0; i < 3; i++)
        {
            sink.Publish(new SecurityEvent
            {
                EventType = SecurityEventTypes.AuthenticationFailed,
                Severity = SecuritySeverity.Medium,
                OccurredAt = DateTimeOffset.UtcNow,
                Subject = "aeg_12345678",
                SourceIp = "203.0.113.7",
                RequestId = marker,
                Details = new Dictionary<string, object?> { ["reason"] = "unknown_key", ["attempt"] = i },
            });
        }

        await writer.StopAsync(Ct);

        await using var db = postgres.CreateContext();
        var rows = await db.SecurityEvents.Where(e => e.RequestId == marker).ToListAsync(Ct);
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r =>
        {
            Assert.Equal(SecuritySeverity.Medium, r.Severity);
            Assert.Equal("auth.failed", r.EventType);
            Assert.Contains("\"reason\": \"unknown_key\"", r.Details);
        });
        Assert.Equal(0, sink.Dropped);
    }

    /// <summary>
    /// Since .NET 10, <c>ExecuteAsync</c> is started on the thread pool with the stopping token, so a host that stops
    /// right after it started can cancel it before it ever runs. Starting with a cancelled token makes that
    /// deterministic: the events queued by then must still reach the database.
    /// </summary>
    [Fact]
    public async Task Security_events_are_flushed_on_stop_even_if_the_writer_never_ran()
    {
        var marker = $"req-{Guid.NewGuid():N}";
        var sink = new ChannelSecurityEventSink(NullLogger<ChannelSecurityEventSink>.Instance);
        var writer = new SecurityEventWriter(sink, new FixtureContextFactory(postgres), NullLogger<SecurityEventWriter>.Instance);
        for (var i = 0; i < 2; i++)
        {
            sink.Publish(new SecurityEvent
            {
                EventType = SecurityEventTypes.AuthenticationFailed,
                Severity = SecuritySeverity.Medium,
                OccurredAt = DateTimeOffset.UtcNow,
                RequestId = marker,
            });
        }

        await writer.StartAsync(new CancellationToken(canceled: true));
        Assert.True(writer.ExecuteTask!.IsCanceled); // ExecuteAsync never ran
        await writer.StopAsync(Ct);

        await using var db = postgres.CreateContext();
        Assert.Equal(2, await db.SecurityEvents.CountAsync(e => e.RequestId == marker, Ct));
    }
}
