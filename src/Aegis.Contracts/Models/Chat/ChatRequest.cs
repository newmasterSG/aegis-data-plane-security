namespace Aegis.Contracts.Models.Chat;

/// <summary>
/// Provider-neutral chat completion request. <see cref="Model"/> is the model name as the
/// provider knows it (e.g. <c>llama3.2:1b</c>), not an Aegis route alias.
/// </summary>
public sealed record ChatRequest
{
    public required string Model { get; init; }
    public required IReadOnlyList<ChatMessage> Messages { get; init; }
    public double? Temperature { get; init; }
    public int? MaxTokens { get; init; }
    public double? TopP { get; init; }
    public IReadOnlyList<string>? Stop { get; init; }
}
