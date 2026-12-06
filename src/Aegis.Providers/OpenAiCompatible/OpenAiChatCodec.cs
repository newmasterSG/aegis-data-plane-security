using System.Text.Json;
using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Models.Chat;

namespace Aegis.Providers.OpenAiCompatible;

/// <summary>
/// Converts between Aegis chat contracts and the OpenAI Chat Completions wire format. Outbound bodies are always
/// built from the contract, never copied from the caller, so unknown or uninspected fields cannot pass through.
/// </summary>
public static class OpenAiChatCodec
{
    public const string ChatCompletionsPath = "v1/chat/completions";

    public static byte[] SerializeRequest(ChatRequest request) =>
        JsonSerializer.SerializeToUtf8Bytes(ToWire(request, stream: false), OpenAiJsonContext.Default.OpenAiChatCompletionRequest);

    /// <exception cref="ProviderException">The body is not a usable completion.</exception>
    public static ChatResponse DeserializeResponse(string provider, ReadOnlySpan<byte> body, string requestedModel)
    {
        try
        {
            var wire = JsonSerializer.Deserialize(body, OpenAiJsonContext.Default.OpenAiChatCompletionResponse)
                ?? throw new ProviderException(provider, "Provider returned an empty JSON body.");
            return FromWire(provider, wire, requestedModel);
        }
        catch (JsonException ex)
        {
            throw new ProviderException(provider, $"Provider returned malformed JSON: {ex.Message}", innerException: ex);
        }
    }

    internal static OpenAiChatCompletionRequest ToWire(ChatRequest request, bool stream) => new()
    {
        Model = request.Model,
        Messages = request.Messages.Select(m => new OpenAiMessage(FormatRole(m.Role), m.Content)).ToList(),
        Temperature = request.Temperature,
        MaxTokens = request.MaxTokens,
        TopP = request.TopP,
        Stop = request.Stop is { Count: > 0 } ? request.Stop : null,
        Stream = stream,
        StreamOptions = stream ? new OpenAiStreamOptions(IncludeUsage: true) : null,
    };

    internal static ChatResponse FromWire(string provider, OpenAiChatCompletionResponse body, string requestedModel)
    {
        var choice = body.Choices?.FirstOrDefault()
            ?? throw new ProviderException(provider, "Provider returned a completion with no choices.");

        return new ChatResponse(
            Id: body.Id ?? string.Empty,
            Model: body.Model ?? requestedModel,
            Message: new ChatMessage(ParseRole(choice.Message?.Role), choice.Message?.Content ?? string.Empty),
            FinishReason: choice.FinishReason,
            Usage: MapUsage(body.Usage));
    }

    internal static TokenUsage? MapUsage(OpenAiUsage? usage) =>
        usage is null ? null : new TokenUsage(usage.PromptTokens, usage.CompletionTokens);

    private static string FormatRole(ChatRole role) => role switch
    {
        ChatRole.System => "system",
        ChatRole.User => "user",
        ChatRole.Assistant => "assistant",
        ChatRole.Tool => "tool",
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown chat role."),
    };

    private static ChatRole ParseRole(string? role) => role switch
    {
        "system" => ChatRole.System,
        "user" => ChatRole.User,
        "tool" => ChatRole.Tool,
        _ => ChatRole.Assistant,
    };
}
