using System.Threading.Channels;
using Aegis.Contracts.Security;
using Microsoft.Extensions.Logging;

namespace Aegis.Infrastructure.SecurityEvents;

/// <summary>
/// Non-blocking front of the security event pipeline. Every event is logged immediately as a structured log entry
/// (for SIEM shipping) and queued for <see cref="SecurityEventWriter"/> to persist. The queue is bounded: under a flood
/// (e.g. credential stuffing) new events are dropped from the database path, counted, and still logged.
/// </summary>
internal sealed partial class ChannelSecurityEventSink : ISecurityEventSink
{
    public const int Capacity = 10_000;

    private readonly ILogger<ChannelSecurityEventSink> _logger;
    private readonly Channel<SecurityEvent> _channel = Channel.CreateBounded<SecurityEvent>(new BoundedChannelOptions(Capacity)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
    });

    private long _dropped;

    public ChannelSecurityEventSink(ILogger<ChannelSecurityEventSink> logger) => _logger = logger;

    public ChannelReader<SecurityEvent> Reader => _channel.Reader;

    public long Dropped => Interlocked.Read(ref _dropped);

    public void Publish(SecurityEvent securityEvent)
    {
        LogSecurityEvent(ToLogLevel(securityEvent.Severity), securityEvent.EventType, securityEvent.Severity,
            securityEvent.TenantId, securityEvent.Subject, securityEvent.SourceIp, securityEvent.RequestId);

        if (!_channel.Writer.TryWrite(securityEvent))
        {
            Interlocked.Increment(ref _dropped);
        }
    }

    public void Complete() => _channel.Writer.TryComplete();

    private static LogLevel ToLogLevel(SecuritySeverity severity) => severity switch
    {
        SecuritySeverity.Info or SecuritySeverity.Low => LogLevel.Information,
        SecuritySeverity.Medium => LogLevel.Warning,
        _ => LogLevel.Error,
    };

    [LoggerMessage(EventId = 4000, Message =
        "Security event {SecurityEventType} severity={Severity} tenant={TenantId} subject={Subject} ip={SourceIp} request={RequestId}")]
    private partial void LogSecurityEvent(LogLevel level, string securityEventType, SecuritySeverity severity,
        Guid? tenantId, string? subject, string? sourceIp, string? requestId);
}
