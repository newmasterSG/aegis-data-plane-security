using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http;
using Yarp.ReverseProxy.Forwarder;
using Yarp.ReverseProxy.Transforms;
using Yarp.ReverseProxy.Transforms.Builder;

namespace Aegis.Gateway.ProviderRouter;

/// <summary>
/// What crosses the boundary in each direction. Nothing is copied by default: not the caller's headers (Aegis key,
/// cookies, tenant, IP), query string or body on the way out, and not the provider's headers, trailers or body on
/// the way back. The answer is captured so the pipeline can inspect it first.
/// </summary>
internal static class ForwardTransforms
{
    public const int MaxResponseBytes = 16 * 1024 * 1024;

    public static void Configure(TransformBuilderContext builder)
    {
        builder.CopyRequestHeaders = false;
        builder.CopyResponseHeaders = false;
        builder.CopyResponseTrailers = false;
        builder.UseDefaultForwarders = false; // no X-Forwarded-*: providers do not need to know who called
        builder.AddRequestTransform(BuildRequest);
        builder.AddResponseTransform(CaptureResponseAsync);
    }

    private static async ValueTask BuildRequest(RequestTransformContext context)
    {
        // Fail closed: no exchange means the request did not come through the pipeline.
        var exchange = context.HttpContext.Features.Get<ForwardExchange>()
            ?? throw new InvalidOperationException("Refusing to forward a request that has not been vetted by the Aegis pipeline.");

        // Not RequestUtilities.MakeDestinationAddress: its PathString would escape the '%' of an already escaped path
        // (a Bedrock model ARN) a second time. The protocol's path is final, and there is no query string.
        var request = context.ProxyRequest;
        var prefix = context.DestinationPrefix;
        request.RequestUri = new Uri((prefix.EndsWith('/') ? prefix : prefix + "/") + exchange.Path, UriKind.Absolute);

        request.Content!.Headers.ContentType = new MediaTypeHeaderValue("application/json", "utf-8");
        request.Content.Headers.ContentLength = exchange.RequestBody.Length;
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        // Last: a signature (SigV4) covers the URI, content headers and body set above.
        await exchange.Protocol.AuthenticateAsync(request, exchange.RequestBody, context.CancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask CaptureResponseAsync(ResponseTransformContext context)
    {
        // Set first: whatever happens below, YARP must not write the provider's answer to the caller.
        context.SuppressResponseBody = true;

        var exchange = context.HttpContext.Features.Get<ForwardExchange>();
        if (exchange is null || context.ProxyResponse is not { } response)
        {
            return;
        }

        exchange.StatusCode = (int)response.StatusCode;
        if (!response.IsSuccessStatusCode)
        {
            return;
        }

        try
        {
            exchange.ResponseBody = await ReadBoundedAsync(response.Content, context.CancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException or InvalidDataException)
        {
            exchange.ReadError = ex;
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxResponseBytes)
            {
                throw new InvalidDataException($"The provider's answer exceeds {MaxResponseBytes} bytes.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
