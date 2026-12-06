using System.Text.Json;
using Aegis.Contracts.Security;
using Aegis.Infrastructure.Persistence;
using Aegis.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Aegis.Infrastructure.SecurityEvents;

/// <summary>Drains <see cref="ChannelSecurityEventSink"/> into <c>security_events</c> in batches.</summary>
internal sealed class SecurityEventWriter(
    ChannelSecurityEventSink sink,
    IDbContextFactory<AegisDbContext> contextFactory,
    ILogger<SecurityEventWriter> logger) : BackgroundService
{
    private const int MaxBatch = 200;

    private static readonly JsonSerializerOptions DetailsJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DictionaryKeyPolicy = null,
    };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<SecurityEvent>(MaxBatch);
        var reported = 0L;

        try
        {
            while (await sink.Reader.WaitToReadAsync(stoppingToken))
            {
                while (batch.Count < MaxBatch && sink.Reader.TryRead(out var item))
                {
                    batch.Add(item);
                }

                await PersistAsync(batch, CancellationToken.None);
                batch.Clear();

                var dropped = sink.Dropped;
                if (dropped != reported)
                {
                    logger.LogError("Security event queue overflowed: {Dropped} events were logged but not persisted", dropped - reported);
                    reported = dropped;
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down: flush what is already queued.
            while (sink.Reader.TryRead(out var item))
            {
                batch.Add(item);
            }

            await PersistAsync(batch, CancellationToken.None);
        }
    }

    private async Task PersistAsync(List<SecurityEvent> batch, CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
        {
            return;
        }

        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            db.SecurityEvents.AddRange(batch.Select(e => new SecurityEventEntry
            {
                OccurredAt = e.OccurredAt,
                EventType = e.EventType,
                Severity = e.Severity,
                TenantId = e.TenantId,
                PrincipalType = e.PrincipalType,
                Subject = Truncate(e.Subject, 256),
                SourceIp = Truncate(e.SourceIp, 64),
                UserAgent = Truncate(e.UserAgent, 512),
                RequestId = Truncate(e.RequestId, 128),
                Details = e.Details is { Count: > 0 } d ? JsonSerializer.Serialize(d, DetailsJson) : null,
            }));
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // Already in the structured log; losing the DB copy must not kill the writer.
            logger.LogError(ex, "Failed to persist {Count} security events", batch.Count);
        }
    }

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];
}
