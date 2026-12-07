namespace Aegis.Gateway.Streaming;

/// <summary>
/// Keep-alive for <c>stream: true</c> requests while the answer is generated and inspected. Aegis holds every answer
/// back until it has been inspected, so a long generation would otherwise leave the connection silent, and load
/// balancers and proxies (AWS ALB, nginx: 60 s by default) close idle connections.
/// </summary>
/// <remarks>
/// Only SSE comment lines are sent, never model text. Once the first one is sent the status is 200, so a blocked
/// answer or a provider failure after that arrives as an SSE <c>error</c> event instead of a 403/502. Prompt blocks
/// are unaffected: the keep-alive only starts once the prompt has been allowed and sent to the model.
/// </remarks>
public sealed class StreamKeepAliveOptions
{
    public const string SectionName = "Aegis:Gateway:StreamKeepAlive";

    public bool Enabled { get; set; } = true;

    /// <summary>How long after forwarding starts the first comment is sent. Faster answers keep their status codes.</summary>
    public TimeSpan Delay { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Time between comments. Keep it well under the shortest idle timeout on the way to the client.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(10);
}
