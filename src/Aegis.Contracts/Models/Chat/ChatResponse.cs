namespace Aegis.Contracts.Models.Chat;

/// <summary>A complete (non-streaming) chat completion.</summary>
public sealed record ChatResponse(
    string Id,
    string Model,
    ChatMessage Message,
    string? FinishReason,
    TokenUsage? Usage);
