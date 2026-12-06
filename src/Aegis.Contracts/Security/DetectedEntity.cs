namespace Aegis.Contracts.Security;

/// <summary>Coarse class of a finding. Policy treats categories differently (e.g. any secret blocks).</summary>
public static class EntityCategories
{
    /// <summary>Personally identifiable information: names, emails, phone numbers, IBANs...</summary>
    public const string Pii = "pii";

    /// <summary>Credentials and key material: API keys, tokens, private keys, passwords.</summary>
    public const string Secret = "secret";

    /// <summary>
    /// Text that tries to override the model's instructions: "ignore previous instructions", forged chat-template
    /// markup, system-prompt extraction. Not a value to redact: the span only marks where the attempt is.
    /// </summary>
    public const string PromptInjection = "prompt_injection";
}

/// <summary>
/// A sensitive span found in a piece of text. <see cref="Start"/>/<see cref="End"/> are UTF-16 indices into that
/// text (End exclusive), so <c>text[Start..End]</c> is the matched value.
/// </summary>
/// <param name="Type">Entity type, e.g. <c>EMAIL_ADDRESS</c>, <c>PERSON</c>, <c>AWS_ACCESS_KEY_ID</c>.</param>
/// <param name="Category">One of <see cref="EntityCategories"/>.</param>
/// <param name="Score">Detector confidence, 0..1.</param>
/// <param name="Detector">Which detector produced it (for diagnostics).</param>
public sealed record DetectedEntity(string Type, string Category, int Start, int End, double Score, string Detector)
{
    public int Length => End - Start;

    public bool Overlaps(int start, int end) => Start < end && start < End;
}
