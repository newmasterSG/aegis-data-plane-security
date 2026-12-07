using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Models.Chat;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Providers.Bedrock;

/// <summary>
/// Amazon Bedrock through the Converse API. Liveness and model listing use the control plane's
/// <c>ListFoundationModels</c>, so a healthy check also proves that the credentials work (IAM:
/// <c>bedrock:ListFoundationModels</c>).
/// </summary>
public sealed class BedrockChatProvider(
    HttpClient httpClient,
    BedrockConverseProtocol protocol,
    IOptions<BedrockOptions> options,
    ILogger<BedrockChatProvider> logger) : IChatModelProvider
{
    /// <summary>Same cap as the gateway's forwarding path.</summary>
    internal const int MaxResponseBytes = 16 * 1024 * 1024;

    private static readonly HashSet<HttpStatusCode> TransientStatusCodes =
    [
        HttpStatusCode.RequestTimeout,
        HttpStatusCode.TooManyRequests,
        HttpStatusCode.InternalServerError,
        HttpStatusCode.BadGateway,
        HttpStatusCode.ServiceUnavailable,
        HttpStatusCode.GatewayTimeout,
    ];

    private readonly Uri _runtime = options.Value.RuntimeAddress;
    private readonly Uri _controlPlane = options.Value.ControlPlaneAddress;

    public string Name => ProviderNames.Bedrock;

    public async Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var body = protocol.SerializeRequest(request);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, new Uri(_runtime, protocol.GetChatPath(request)))
        {
            Content = new ByteArrayContent(body),
        };
        httpRequest.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        var answer = await SendAsync(httpRequest, body, cancellationToken).ConfigureAwait(false);
        return protocol.DeserializeResponse(Name, answer, request.Model);
    }

    /// <summary>
    /// One chunk with the whole answer. The gateway holds every answer back for inspection anyway, so Converse's
    /// binary event stream (<c>ConverseStream</c>) would not make the first token reach the caller sooner.
    /// </summary>
    public async IAsyncEnumerable<ChatStreamChunk> StreamAsync(
        ChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await CompleteAsync(request, cancellationToken).ConfigureAwait(false);
        yield return new ChatStreamChunk(response.Id, response.Model, response.Message.Content, response.FinishReason, response.Usage);
    }

    /// <summary>Foundation models with text output. Inference profiles are not listed.</summary>
    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_controlPlane, "foundation-models?byOutputModality=TEXT"));
        var body = await SendAsync(request, [], cancellationToken).ConfigureAwait(false);

        try
        {
            var list = JsonSerializer.Deserialize(body, BedrockJsonContext.Default.FoundationModelList);
            return list?.ModelSummaries?.Select(m => m.ModelId).ToList() ?? [];
        }
        catch (JsonException ex)
        {
            throw new ProviderException(Name, $"Provider returned malformed JSON: {ex.Message}", innerException: ex);
        }
    }

    public async Task<bool> PingAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await ListModelsAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Liveness probe of Amazon Bedrock in {Region} failed", options.Value.Region);
            return false;
        }
    }

    private async Task<byte[]> SendAsync(HttpRequestMessage request, byte[] body, CancellationToken cancellationToken)
    {
        await protocol.AuthenticateAsync(request, body, cancellationToken).ConfigureAwait(false);

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProviderException(Name, $"Request to {Name} timed out after {httpClient.Timeout}.", isTransient: true, innerException: ex);
        }
        catch (HttpRequestException ex)
        {
            throw new ProviderException(Name, $"Could not reach {Name}: {ex.Message}", ex.StatusCode, isTransient: true, innerException: ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                // The body is not read or logged: Bedrock's validation errors can quote the prompt. The error type
                // (e.g. AccessDeniedException, ThrottlingException) is enough to act on.
                var errorType = response.Headers.TryGetValues("x-amzn-ErrorType", out var values)
                    ? values.First().Split(':')[0]
                    : "unknown";
                logger.LogWarning("Amazon Bedrock returned {StatusCode} ({ErrorType}) for {Method} {Path}",
                    (int)response.StatusCode, errorType, request.Method, request.RequestUri?.AbsolutePath);

                throw new ProviderException(Name, $"{Name} returned {(int)response.StatusCode} ({errorType}).",
                    response.StatusCode, TransientStatusCodes.Contains(response.StatusCode));
            }

            // Already buffered (ResponseContentRead), within HttpClient.MaxResponseContentBufferSize.
            return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
