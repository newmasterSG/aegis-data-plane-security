using System.Net;
using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Models.Chat;
using Aegis.Gateway.Streaming;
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
/// <param name="keepAlive">Armed once a vetted request goes out; <c>null</c> for non-streaming requests.</param>
internal sealed class YarpModelForwarder(
    HttpContext http,
    RequestDelegate next,
    ProviderClusters providers,
    IProxyStateLookup proxyState,
    SseKeepAlive? keepAlive = null) : IModelForwarder
{
    public bool CanForward(string provider) => providers.TryGet(provider, out _);

    public async Task<ChatResponse> ForwardAsync(string provider, ChatRequest request, CancellationToken cancellationToken = default)
    {
        if (!providers.TryGet(provider, out var endpoint) || !proxyState.TryGetCluster(endpoint.Name, out var cluster))
        {
            throw new ProviderException(provider, $"No cluster for provider '{provider}'.");
        }

        var protocol = OpenAiChatProtocol.For(endpoint);
        var exchange = new ForwardExchange(endpoint, protocol, protocol.GetChatPath(request), protocol.SerializeRequest(request));
        http.Features.Set(exchange);
        ReplaceRequestBody(exchange.RequestBody);

        // From here the prompt has been allowed: a slow answer may start the keep-alive on the real response.
        keepAlive?.Arm();

        // YARP writes the provider's status line (with its free-text reason phrase) and its own error statuses to the
        // response. Give it a throwaway one, so none of that reaches the caller, who only ever gets Aegis' answer.
        var response = http.Features.Get<IHttpResponseFeature>();
        var body = http.Features.Get<IHttpResponseBodyFeature>();
        var sandbox = new ResponseSandbox();
        http.Features.Set<IHttpResponseFeature>(sandbox);
        http.Features.Set<IHttpResponseBodyFeature>(sandbox);
        try
        {
            http.ReassignProxyRequest(cluster);
            await next(http).ConfigureAwait(false);
        }
        finally
        {
            http.Features.Set(response);
            http.Features.Set(body);
        }

        if (sandbox.HasStarted)
        {
            // Cannot happen while the transforms suppress the body, and it would only have reached the sandbox. Fail
            // anyway: the proxy is not behaving as this code assumes.
            throw new InvalidOperationException("The proxy tried to write the provider's answer to the client.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        ThrowOnFailure(endpoint, exchange);

        return protocol.DeserializeResponse(endpoint.Name, exchange.ResponseBody, request.Model);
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
