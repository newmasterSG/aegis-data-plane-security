using System.Text.Json.Serialization;

namespace Aegis.Providers.OpenAiCompatible;

// Wire DTOs for the OpenAI-compatible Chat Completions API as served by Ollama (/v1) and vLLM.
// Internal on purpose: nothing outside Aegis.Providers should depend on a provider's wire format.

internal sealed record OpenAiChatCompletionRequest
{
    public required string Model { get; init; }
    public required IReadOnlyList<OpenAiMessage> Messages { get; init; }
    public double? Temperature { get; init; }
    public int? MaxTokens { get; init; }
    public double? TopP { get; init; }
    public IReadOnlyList<string>? Stop { get; init; }
    public bool Stream { get; init; }
    public OpenAiStreamOptions? StreamOptions { get; init; }
}

internal sealed record OpenAiStreamOptions(bool IncludeUsage);

internal sealed record OpenAiMessage(string? Role, string? Content);

internal sealed record OpenAiChatCompletionResponse
{
    public string? Id { get; init; }
    public string? Model { get; init; }
    public IReadOnlyList<OpenAiChoice>? Choices { get; init; }
    public OpenAiUsage? Usage { get; init; }
}

internal sealed record OpenAiChoice(int Index, OpenAiMessage? Message, string? FinishReason);

internal sealed record OpenAiChatCompletionChunk
{
    public string? Id { get; init; }
    public string? Model { get; init; }
    public IReadOnlyList<OpenAiChunkChoice>? Choices { get; init; }
    public OpenAiUsage? Usage { get; init; }

    /// <summary>Some servers report mid-stream failures as an <c>error</c> object inside a <c>data:</c> event.</summary>
    public OpenAiError? Error { get; init; }
}

internal sealed record OpenAiChunkChoice(int Index, OpenAiMessage? Delta, string? FinishReason);

internal sealed record OpenAiUsage(int PromptTokens, int CompletionTokens, int TotalTokens);

internal sealed record OpenAiError(string? Message, string? Type);

internal sealed record OpenAiModelList(IReadOnlyList<OpenAiModel>? Data);

internal sealed record OpenAiModel(string Id);

internal sealed record OllamaTagList(IReadOnlyList<OllamaTag>? Models);

internal sealed record OllamaTag(string Name);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(OpenAiChatCompletionRequest))]
[JsonSerializable(typeof(OpenAiChatCompletionResponse))]
[JsonSerializable(typeof(OpenAiChatCompletionChunk))]
[JsonSerializable(typeof(OpenAiModelList))]
[JsonSerializable(typeof(OllamaTagList))]
internal sealed partial class OpenAiJsonContext : JsonSerializerContext;
