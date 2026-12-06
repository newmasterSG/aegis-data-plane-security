namespace Aegis.Contracts.Models.Chat;

/// <summary>Token accounting reported by the model provider.</summary>
public sealed record TokenUsage(int PromptTokens, int CompletionTokens)
{
    public int TotalTokens => PromptTokens + CompletionTokens;
}
