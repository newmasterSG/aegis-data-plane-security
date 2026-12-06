using System.Net;
using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Models.Chat;
using Aegis.Providers.OpenAiCompatible;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Yarp.ReverseProxy;
using Yarp.ReverseProxy.Forwarder;

namespace Aegis.Gateway.ProviderRouter;

/// <summary>
/// Runs the rest of the YARP pipeline (destination selection, forwarding) for one request, against the cluster of the
/// provider that the model route names.
/// </summary>
internal sealed class YarpModelForwarder(
    HttpContext http,
    RequestDelegate next,
    ProviderClusters providers,
    IProxyStateLookup proxyState) : IModelForwarder
{
    public bool CanForward(string provider) => providers.TryGet(provider, out _);

    public async Task<ChatResponse> ForwardAsync(string provider, ChatRequest request, CancellationToken cancellationToken = default)
    {
        if (!providers.TryGet(provider, out var endpoint) || !proxyState.TryGetCluster(endpoint.Name, out var cluster))
        {
            throw new ProviderException(provider, $"No cluster for provider '{provider}'.");
        }

        var exchange = new ForwardExchange(endpoint, OpenAiChatCodec.SerializeRequest(request));
        http.Features.Set(exchange);
        ReplaceRequestBody(exchange.RequestBody);

        http.ReassignProxyRequest(cluster);
        await next(http).ConfigureAwait(false);

        if (http.Response.HasStarted)
        {
            // Cannot happen while the transforms suppress the body. If it ever does, cut the connection rather than
            // let uninspected output through.
            http.Abort();
            throw new InvalidOperationException("The proxy wrote to the client before the answer was inspected.");
        }

        // YARP copies the provider's status line, including its free-text reason phrase. The caller gets ours.
        http.Response.StatusCode = StatusCodes.Status200OK;
        if (http.Features.Get<IHttpResponseFeature>() is { } response)
        {
            response.ReasonPhrase = null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        ThrowOnFailure(endpoint, exchange);

        return OpenAiChatCodec.DeserializeResponse(endpoint.Name, exchange.ResponseBody, request.Model);
    }

    private void ReplaceRequestBody(byte[] body)
    {
        http.Request.Body = new MemoryStream(body, writable: false);
        http.Request.Headers.Remove("Transfer-Encoding"); // the caller may have sent chunked; ours has a known length
        http.Request.ContentLength = body.Length;
    }

    private void ThrowOnFailure(ProviderEndpoint endpoint, ForwardExchange exchange)
    {
        if (http.GetForwarderErrorFeature() is { } error)
        {
            throw error.Error is ForwarderError.RequestTimedOut
                ? TimedOut(endpoint, error.Exception)
                : new ProviderException(endpoint.Name, $"Could not forward to {endpoint.Name}: {error.Error}.",
                    isTransient: true, innerException: error.Exception);
        }

        switch (exchange.ReadError)
        {
            case null:
                break;
            case OperationCanceledException ex:
                throw TimedOut(endpoint, ex);
            default:
                throw new ProviderException(endpoint.Name, $"Could not read the answer of {endpoint.Name}: {exchange.ReadError.Message}",
                    isTransient: exchange.ReadError is not InvalidDataException, innerException: exchange.ReadError);
        }

        if (exchange.ResponseBody is null)
        {
            // The body is not read or logged: providers echo prompt text in error messages.
            throw new ProviderException(endpoint.Name, $"{endpoint.Name} returned status {exchange.StatusCode}.",
                (HttpStatusCode?)exchange.StatusCode,
                isTransient: exchange.StatusCode is 408 or 429 or 500 or 502 or 503 or 504);
        }
    }

    private static ProviderException TimedOut(ProviderEndpoint endpoint, Exception? cause) =>
        new(endpoint.Name, $"Request to {endpoint.Name} timed out after {endpoint.RequestTimeout}.",
            isTransient: true, innerException: new TaskCanceledException("Provider timeout.", cause));
}
