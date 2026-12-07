using System.Text.Json;
using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Models.Chat;

namespace Aegis.Providers.Bedrock;

/// <summary>
/// Converts between Aegis chat contracts and the Bedrock Converse API. Outbound bodies are always built from the
/// contract, never copied from the caller, so unknown or uninspected fields cannot pass through.
/// </summary>
internal static class BedrockConverseCodec
{
    /// <summary>
    /// <paramref name="modelId"/> is a model ID (<c>amazon.nova-lite-v1:0</c>), an inference profile ID
    /// (<c>eu.anthropic.claude-...</c>) or an ARN. It is escaped whole: ARNs contain <c>/</c> and <c>:</c>.
    /// </summary>
    public static string ConversePath(string modelId) => $"model/{Uri.EscapeDataString(modelId)}/converse";

    public static byte[] SerializeRequest(ChatRequest request) =>
        JsonSerializer.SerializeToUtf8Bytes(ToWire(request), BedrockJsonContext.Default.ConverseRequest);

    /// <exception cref="ProviderException">The body is not a usable completion.</exception>
    public static ChatResponse DeserializeResponse(string provider, ReadOnlySpan<byte> body, string requestedModel)
    {
        try
        {
            var wire = JsonSerializer.Deserialize(body, BedrockJsonContext.Default.ConverseResponse)
                ?? throw new ProviderException(provider, "Provider returned an empty JSON body.");
            return FromWire(provider, wire, requestedModel);
        }
        catch (JsonException ex)
        {
            throw new ProviderException(provider, $"Provider returned malformed JSON: {ex.Message}", innerException: ex);
        }
    }

    /// <remarks>
    /// Converse takes system prompts apart from the conversation, so every system message becomes a system block, in
    /// order. It also wants user and assistant turns to alternate: consecutive messages of one role become one message
    /// with several text blocks.
    /// </remarks>
    internal static ConverseRequest ToWire(ChatRequest request)
    {
        var system = new List<ConverseContentBlock>();
        var messages = new List<(string Role, List<ConverseContentBlock> Content)>();

        foreach (var message in request.Messages)
        {
            if (message.Role == ChatRole.System)
            {
                system.Add(new ConverseContentBlock(message.Content));
                continue;
            }

            var role = message.Role switch
            {
                ChatRole.User => "user",
                ChatRole.Assistant => "assistant",
                _ => throw new ArgumentException($"Bedrock Converse does not take '{message.Role}' messages without tool metadata.", nameof(request)),
            };

            if (messages.Count > 0 && messages[^1].Role == role)
            {
                messages[^1].Content.Add(new ConverseContentBlock(message.Content));
            }
            else
            {
                messages.Add((role, [new ConverseContentBlock(message.Content)]));
            }
        }

        var hasInference = request.MaxTokens is not null || request.Temperature is not null || request.TopP is not null
            || request.Stop is { Count: > 0 };

        return new ConverseRequest
        {
            Messages = messages.Select(m => new ConverseMessage(m.Role, m.Content)).ToList(),
            System = system.Count > 0 ? system : null,
            InferenceConfig = hasInference
                ? new ConverseInferenceConfig(
                    request.MaxTokens,
                    request.Temperature,
                    request.TopP,
                    request.Stop is { Count: > 0 } ? request.Stop : null)
                : null,
        };
    }

    internal static ChatResponse FromWire(string provider, ConverseResponse body, string requestedModel)
    {
        var message = body.Output?.Message
            ?? throw new ProviderException(provider, "Provider returned a completion with no output message.");

        // Only text reaches the caller (and the response inspection). Reasoning and tool-use blocks are dropped.
        var text = string.Concat((message.Content ?? []).Select(b => b.Text));

        return new ChatResponse(
            Id: string.Empty, // Converse has no completion ID; the gateway issues its own.
            Model: requestedModel,
            Message: ChatMessage.Assistant(text),
            FinishReason: MapStopReason(body.StopReason),
            Usage: body.Usage is { } usage ? new TokenUsage(usage.InputTokens, usage.OutputTokens) : null);
    }

    /// <summary>Converse stop reasons in the OpenAI vocabulary the gateway returns.</summary>
    internal static string? MapStopReason(string? stopReason) => stopReason switch
    {
        null => null,
        "end_turn" or "stop_sequence" => "stop",
        "max_tokens" or "model_context_window_exceeded" => "length",
        "guardrail_intervened" or "content_filtered" => "content_filter",
        "tool_use" => "tool_calls",
        _ => stopReason,
    };
}
