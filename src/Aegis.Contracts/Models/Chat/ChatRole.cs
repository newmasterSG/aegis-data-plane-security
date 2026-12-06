namespace Aegis.Contracts.Models.Chat;

/// <summary>Author of a chat message, in the OpenAI-compatible role vocabulary.</summary>
public enum ChatRole
{
    System,
    User,
    Assistant,
    Tool,
}
