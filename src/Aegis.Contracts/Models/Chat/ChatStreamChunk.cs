namespace Aegis.Contracts.Models.Chat;

/// <summary>
/// One incremental piece of a streamed chat completion. The final chunk usually carries
/// <see cref="FinishReason"/> and, when the provider reports it, <see cref="Usage"/>.
/// </summary>
public sealed record ChatStreamChunk(
    string Id,
    string Model,
    string ContentDelta,
    string? FinishReason = null,
    TokenUsage? Usage = null);
