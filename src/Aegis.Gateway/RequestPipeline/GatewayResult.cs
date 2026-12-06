using Aegis.Contracts.Models.Chat;
using Aegis.Contracts.Policy;

namespace Aegis.Gateway.RequestPipeline;

/// <summary>Outcome of <see cref="ChatCompletionPipeline"/>: a response, or an OpenAI-style error.</summary>
public sealed record GatewayResult
{
    public ChatResponse? Response { get; init; }

    public int StatusCode { get; init; } = 200;

    /// <summary>OpenAI error <c>type</c>, e.g. <c>invalid_request_error</c>.</summary>
    public string? ErrorType { get; init; }

    /// <summary>Machine-readable code, e.g. <c>aegis_policy_blocked</c>.</summary>
    public string? ErrorCode { get; init; }

    public string? ErrorMessage { get; init; }

    public PolicyAction? RequestAction { get; init; }

    public PolicyAction? ResponseAction { get; init; }

    public bool IsSuccess => Response is not null;

    public static GatewayResult Success(ChatResponse response, PolicyAction requestAction, PolicyAction responseAction) =>
        new() { Response = response, RequestAction = requestAction, ResponseAction = responseAction };

    public static GatewayResult Failure(int statusCode, string errorType, string errorCode, string message) =>
        new() { StatusCode = statusCode, ErrorType = errorType, ErrorCode = errorCode, ErrorMessage = message };
}
