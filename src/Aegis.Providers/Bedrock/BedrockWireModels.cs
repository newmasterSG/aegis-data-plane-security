using System.Text.Json.Serialization;

namespace Aegis.Providers.Bedrock;

// Wire DTOs for the Bedrock Converse API (POST /model/{modelId}/converse) and ListFoundationModels.
// https://docs.aws.amazon.com/bedrock/latest/APIReference/API_runtime_Converse.html
// Internal on purpose: nothing outside Aegis.Providers should depend on a provider's wire format.

internal sealed record ConverseRequest
{
    public required IReadOnlyList<ConverseMessage> Messages { get; init; }
    public IReadOnlyList<ConverseContentBlock>? System { get; init; }
    public ConverseInferenceConfig? InferenceConfig { get; init; }
}

internal sealed record ConverseMessage(string? Role, IReadOnlyList<ConverseContentBlock>? Content);

/// <summary>Only text is sent. Answers may hold other block types (reasoning, tool use); those have no <c>text</c>.</summary>
internal sealed record ConverseContentBlock(string? Text);

internal sealed record ConverseInferenceConfig(
    int? MaxTokens,
    double? Temperature,
    double? TopP,
    IReadOnlyList<string>? StopSequences);

internal sealed record ConverseResponse(ConverseOutput? Output, string? StopReason, ConverseUsage? Usage);

internal sealed record ConverseOutput(ConverseMessage? Message);

internal sealed record ConverseUsage(int InputTokens, int OutputTokens, int TotalTokens);

internal sealed record FoundationModelList(IReadOnlyList<FoundationModelSummary>? ModelSummaries);

internal sealed record FoundationModelSummary(string ModelId);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ConverseRequest))]
[JsonSerializable(typeof(ConverseResponse))]
[JsonSerializable(typeof(FoundationModelList))]
internal sealed partial class BedrockJsonContext : JsonSerializerContext;
