using Aegis.Contracts.Security;

namespace Aegis.Security.Inspection;

/// <summary>Runs all detectors over each text concurrently and merges their findings.</summary>
public sealed class ContentInspector(IEnumerable<IContentDetector> detectors) : IContentInspector
{
    private readonly IContentDetector[] _detectors = detectors.ToArray();

    public async Task<IReadOnlyList<IReadOnlyList<DetectedEntity>>> InspectAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default)
    {
        var perText = await Task.WhenAll(texts.Select(t => InspectOneAsync(t, cancellationToken))).ConfigureAwait(false);
        return perText;
    }

    private async Task<IReadOnlyList<DetectedEntity>> InspectOneAsync(string text, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var results = await Task.WhenAll(_detectors.Select(d => d.DetectAsync(text, cancellationToken))).ConfigureAwait(false);
        return EntityMerger.Merge(results.SelectMany(r => r));
    }
}
