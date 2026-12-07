using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Aegis.Gateway.Streaming;

/// <summary>
/// Sends SSE comment lines (<c>: aegis-inspecting</c>) on a streaming request while its answer is still being
/// generated and inspected. Writes only comments: no model text ever goes out from here.
/// </summary>
/// <remarks>
/// Works on the response features captured when the request arrived, not on <c>HttpContext.Response</c>: while YARP
/// forwards, the context's response is a <see cref="ProviderRouter.ResponseSandbox"/>. Only this class touches the
/// real response until <see cref="StopAsync"/> returns.
/// </remarks>
internal sealed class SseKeepAlive(
    IHttpResponseFeature response,
    IHttpResponseBodyFeature body,
    StreamKeepAliveOptions options,
    TimeProvider time,
    CancellationToken requestAborted)
{
    private static readonly byte[] Comment = ": aegis-inspecting\n\n"u8.ToArray();

    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
    private Task? _loop;

    /// <summary>
    /// True once the response has been committed as a 200 event stream. The caller must then finish it as SSE: an
    /// error can only be an <c>error</c> event.
    /// </summary>
    public bool Committed { get; private set; }

    /// <summary>Starts the timer. Called when the vetted request goes to the provider; idempotent.</summary>
    public void Arm() => _loop ??= RunAsync(_stop.Token);

    /// <summary>Stops sending. After this, <see cref="Committed"/> is final and the response is the caller's again.</summary>
    public async Task StopAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            await _loop.ConfigureAwait(false);
        }

        _stop.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(options.Delay, time, cancellationToken).ConfigureAwait(false);

            // Committed before StartAsync: from here on the status line may already be on the wire.
            Committed = true;
            response.StatusCode = StatusCodes.Status200OK;
            response.Headers.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache";
            response.Headers["X-Accel-Buffering"] = "no"; // nginx: pass events on, do not buffer them
            await body.StartAsync(cancellationToken).ConfigureAwait(false);

            while (true)
            {
                await body.Stream.WriteAsync(Comment, cancellationToken).ConfigureAwait(false);
                await body.Stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                await Task.Delay(options.Interval, time, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped, or the client went away. Either way the pipeline decides what happens next.
        }
        catch (IOException)
        {
            // The connection broke; the pipeline sees the abort through RequestAborted.
        }
    }
}
