using System.Text.Json;
using Aegis.Contracts.Editions;
using Aegis.Contracts.Gateway;
using Aegis.Gateway.OpenAi;
using Aegis.Gateway.RequestPipeline;
using Aegis.Gateway.Streaming;
using Microsoft.AspNetCore.Http;
using Yarp.ReverseProxy;

namespace Aegis.Gateway.ProviderRouter;

/// <summary>
/// OpenAI-compatible <c>POST /v1/chat/completions</c>. First step of the YARP proxy pipeline: the rest of that
/// pipeline (<c>next</c>) only runs when <see cref="ChatCompletionPipeline"/> decides to forward, and its answer comes
/// back here for inspection before anything is written to the caller.
/// </summary>
internal sealed class ChatCompletionsMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(
        HttpContext http,
        ChatCompletionPipeline pipeline,
        IGatewayCallerResolver callers,
        ProviderClusters providers,
        IProxyStateLookup proxyState,
        IEdition edition,
        TimeProvider time)
    {
        var requestId = http.TraceIdentifier;

        // Applied when the response starts, so YARP clearing the response on a failure cannot drop it.
        http.Response.OnStarting(() =>
        {
            http.Response.Headers["x-aegis-request-id"] = requestId;
            return Task.CompletedTask;
        });

        ChatCompletionRequestDto? dto;
        try
        {
            dto = await http.Request.ReadFromJsonAsync(GatewayJsonContext.Default.ChatCompletionRequestDto, http.RequestAborted);
        }
        catch (JsonException ex)
        {
            await WriteErrorAsync(http, 400, "invalid_request_error", "invalid_json", $"Request body is not valid JSON: {ex.Message}");
            return;
        }
        catch (InvalidOperationException)
        {
            await WriteErrorAsync(http, 415, "invalid_request_error", "unsupported_media_type", "Content-Type must be application/json.");
            return;
        }

        if (!OpenAiMapper.TryMapRequest(dto, out var request, out var error))
        {
            await WriteErrorAsync(http, 400, "invalid_request_error", "invalid_request", error);
            return;
        }

        var (caller, callerError) = await callers.ResolveAsync(http.User, http.RequestAborted);
        if (caller is null)
        {
            await WriteErrorAsync(http, 403, "permission_error", "no_tenant", callerError!);
            return;
        }

        if (caller.PrincipalType == PrincipalTypes.User && edition.CheckPeopleOnGateway() is { } refusal)
        {
            var type = refusal.StatusCode == StatusCodes.Status503ServiceUnavailable ? "service_unavailable" : "permission_error";
            await WriteErrorAsync(http, refusal.StatusCode, type, refusal.Code, refusal.Message);
            return;
        }

        var forwarder = new YarpModelForwarder(http, next, providers, proxyState);
        var result = await pipeline.ExecuteAsync(caller, request, requestId, forwarder, http.RequestAborted);

        if (result.RequestAction is { } requestAction)
        {
            http.Response.Headers["x-aegis-request-action"] = requestAction.ToString().ToLowerInvariant();
        }

        if (result.ResponseAction is { } responseAction)
        {
            http.Response.Headers["x-aegis-response-action"] = responseAction.ToString().ToLowerInvariant();
        }

        if (!result.IsSuccess)
        {
            await WriteErrorAsync(http, result.StatusCode, result.ErrorType!, result.ErrorCode, result.ErrorMessage!);
            return;
        }

        var id = "chatcmpl-" + Guid.CreateVersion7().ToString("N");
        var created = time.GetUtcNow().ToUnixTimeSeconds();

        if (dto!.Stream)
        {
            http.Response.ContentType = "text/event-stream";
            http.Response.Headers.CacheControl = "no-cache";
            await SseWriter.WriteAsync(http.Response.Body, id, created, result.Response!, http.RequestAborted);
            return;
        }

        await http.Response.WriteAsJsonAsync(
            OpenAiMapper.ToCompletion(id, created, result.Response!),
            GatewayJsonContext.Default.ChatCompletionDto,
            cancellationToken: http.RequestAborted);
    }

    private static Task WriteErrorAsync(HttpContext http, int status, string type, string? code, string message)
    {
        http.Response.StatusCode = status;
        return http.Response.WriteAsJsonAsync(
            new ErrorEnvelopeDto(new ErrorDto(message, type, code)),
            GatewayJsonContext.Default.ErrorEnvelopeDto,
            cancellationToken: http.RequestAborted);
    }
}
