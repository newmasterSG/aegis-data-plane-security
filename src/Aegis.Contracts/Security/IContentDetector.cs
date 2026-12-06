namespace Aegis.Contracts.Security;

/// <summary>Finds sensitive spans in text. Implementations: Presidio (PII), regex secret patterns, ...</summary>
public interface IContentDetector
{
    string Name { get; }

    /// <exception cref="GuardrailUnavailableException">The detector could not run (e.g. Presidio is down).</exception>
    Task<IReadOnlyList<DetectedEntity>> DetectAsync(string text, CancellationToken cancellationToken = default);
}

/// <summary>Runs every registered <see cref="IContentDetector"/> and merges their findings.</summary>
public interface IContentInspector
{
    /// <summary>
    /// Inspects each text independently. Result <c>i</c> holds non-overlapping entities for <c>texts[i]</c>,
    /// ordered by position.
    /// </summary>
    /// <exception cref="GuardrailUnavailableException">Any detector could not run. Callers must fail closed.</exception>
    Task<IReadOnlyList<IReadOnlyList<DetectedEntity>>> InspectAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default);
}
