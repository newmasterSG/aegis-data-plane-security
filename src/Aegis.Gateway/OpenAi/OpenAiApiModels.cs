using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aegis.Gateway.OpenAi;

// The public, OpenAI-compatible surface of the gateway: existing OpenAI SDKs can point at Aegis by changing the
// base URL and key. Only text chat is supported for now (no tools, images or multi-part content).

public sealed record ChatCompletionRequestDto
{
    public string? Model { get; init; }

    public List<ChatMessageDto>? Messages { get; init; }

    public double? Temperature { get; init; }

    public int? MaxTokens { get; init; }

    /// <summary>Newer OpenAI name for <see cref="MaxTokens"/>.</summary>
    public int? MaxCompletionTokens { get; init; }

    public double? TopP { get; init; }

    /// <summary>A string or an array of strings.</summary>
    public JsonElement? Stop { get; init; }

    public bool Stream { get; init; }
}

public sealed record ChatMessageDto(string? Role, string? Content);

public sealed record ChatCompletionDto(
    string Id,
    string Object,
    long Created,
    string Model,
    IReadOnlyList<ChoiceDto> Choices,
    UsageDto? Usage);

public sealed record ChoiceDto(int Index, ChatMessageDto Message, string? FinishReason);

public sealed record ChatCompletionChunkDto(
    string Id,
    string Object,
    long Created,
    string Model,
    IReadOnlyList<ChunkChoiceDto> Choices,
    UsageDto? Usage);

public sealed record ChunkChoiceDto(int Index, DeltaDto Delta, string? FinishReason);

public sealed record DeltaDto(string? Role, string? Content);

public sealed record UsageDto(int PromptTokens, int CompletionTokens, int TotalTokens);

public sealed record ErrorEnvelopeDto(ErrorDto Error);

public sealed record ErrorDto(string Message, string Type, string? Code);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ChatCompletionRequestDto))]
[JsonSerializable(typeof(ChatCompletionDto))]
[JsonSerializable(typeof(ChatCompletionChunkDto))]
[JsonSerializable(typeof(ErrorEnvelopeDto))]
public sealed partial class GatewayJsonContext : JsonSerializerContext;
