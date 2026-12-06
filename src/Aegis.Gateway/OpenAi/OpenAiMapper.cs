using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Aegis.Contracts.Models.Chat;

namespace Aegis.Gateway.OpenAi;

/// <summary>Validates and converts between the public OpenAI wire format and Aegis contracts.</summary>
public static class OpenAiMapper
{
    public const int MaxMessages = 256;

    public static bool TryMapRequest(
        ChatCompletionRequestDto? dto,
        [NotNullWhen(true)] out ChatRequest? request,
        [NotNullWhen(false)] out string? error)
    {
        request = null;

        if (dto is null)
        {
            error = "Request body is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.Model))
        {
            error = "'model' is required.";
            return false;
        }

        if (dto.Messages is not { Count: > 0 })
        {
            error = "'messages' must contain at least one message.";
            return false;
        }

        if (dto.Messages.Count > MaxMessages)
        {
            error = $"'messages' may contain at most {MaxMessages} messages.";
            return false;
        }

        var messages = new List<ChatMessage>(dto.Messages.Count);
        for (var i = 0; i < dto.Messages.Count; i++)
        {
            var m = dto.Messages[i];
            ChatRole? role = m?.Role switch
            {
                "system" or "developer" => ChatRole.System,
                "user" => ChatRole.User,
                "assistant" => ChatRole.Assistant,
                _ => null,
            };

            if (role is null)
            {
                error = $"messages[{i}].role must be one of system, developer, user, assistant.";
                return false;
            }

            if (m!.Content is null)
            {
                error = $"messages[{i}].content must be a string.";
                return false;
            }

            messages.Add(new ChatMessage(role.Value, m.Content));
        }

        if (dto.Temperature is < 0 or > 2)
        {
            error = "'temperature' must be between 0 and 2.";
            return false;
        }

        if (dto.TopP is <= 0 or > 1)
        {
            error = "'top_p' must be greater than 0 and at most 1.";
            return false;
        }

        var maxTokens = dto.MaxCompletionTokens ?? dto.MaxTokens;
        if (maxTokens is <= 0)
        {
            error = "'max_tokens' must be positive.";
            return false;
        }

        if (!TryReadStop(dto.Stop, out var stop, out error))
        {
            return false;
        }

        request = new ChatRequest
        {
            Model = dto.Model,
            Messages = messages,
            Temperature = dto.Temperature,
            MaxTokens = maxTokens,
            TopP = dto.TopP,
            Stop = stop,
        };
        error = null;
        return true;
    }

    public static ChatCompletionDto ToCompletion(string id, long created, ChatResponse response) =>
        new(
            id,
            "chat.completion",
            created,
            response.Model,
            [new ChoiceDto(0, new ChatMessageDto("assistant", response.Message.Content), response.FinishReason ?? "stop")],
            ToUsage(response.Usage));

    public static UsageDto? ToUsage(TokenUsage? usage) =>
        usage is null ? null : new UsageDto(usage.PromptTokens, usage.CompletionTokens, usage.TotalTokens);

    private static bool TryReadStop(JsonElement? stop, out IReadOnlyList<string>? values, [NotNullWhen(false)] out string? error)
    {
        values = null;
        error = null;

        if (stop is not { } element || element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            values = [element.GetString()!];
            return true;
        }

        if (element.ValueKind == JsonValueKind.Array && element.GetArrayLength() <= 4
            && element.EnumerateArray().All(e => e.ValueKind == JsonValueKind.String))
        {
            values = element.EnumerateArray().Select(e => e.GetString()!).ToList();
            return true;
        }

        error = "'stop' must be a string or an array of up to 4 strings.";
        return false;
    }
}
