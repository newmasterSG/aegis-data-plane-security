using System.Net.Http.Json;
using System.Text.Json;
using Aegis.Contracts.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Security.PiiDetection;

/// <summary>
/// PII detection through Microsoft Presidio Analyzer (NER + pattern + checksum recognizers).
/// Any failure to get an answer is a <see cref="GuardrailUnavailableException"/>, never "no PII found".
/// </summary>
public sealed class PresidioPiiDetector(
    HttpClient httpClient,
    IOptions<PresidioOptions> options,
    ILogger<PresidioPiiDetector> logger) : IContentDetector
{
    public const string ComponentName = "presidio";

    public string Name => ComponentName;

    public async Task<IReadOnlyList<DetectedEntity>> DetectAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var settings = options.Value;
        var request = new PresidioAnalyzeRequest(
            text,
            settings.Language,
            settings.ScoreThreshold,
            settings.Entities is { Length: > 0 } configured ? configured : PresidioOptions.DefaultEntities);

        List<PresidioRecognizerResult>? results;
        try
        {
            using var response = await httpClient
                .PostAsJsonAsync("analyze", request, PresidioJsonContext.Default.PresidioAnalyzeRequest, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                logger.LogWarning("Presidio returned {StatusCode}: {Body}", (int)response.StatusCode, Truncate(body));
                throw new GuardrailUnavailableException(ComponentName, $"Presidio returned {(int)response.StatusCode}.");
            }

            results = await response.Content
                .ReadFromJsonAsync(PresidioJsonContext.Default.ListPresidioRecognizerResult, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GuardrailUnavailableException(ComponentName, "Presidio did not answer in time.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new GuardrailUnavailableException(ComponentName, $"Presidio is unreachable: {ex.Message}", ex);
        }
        catch (JsonException ex)
        {
            throw new GuardrailUnavailableException(ComponentName, "Presidio returned malformed JSON.", ex);
        }

        if (results is null or { Count: 0 })
        {
            return [];
        }

        var map = CodePointMap.Create(text);
        var entities = new List<DetectedEntity>(results.Count);
        foreach (var result in results)
        {
            var start = map.ToUtf16(result.Start, text.Length);
            var end = map.ToUtf16(result.End, text.Length);
            if (start < 0 || end <= start || end > text.Length)
            {
                logger.LogWarning("Ignoring Presidio result {Type} with invalid span {Start}..{End}",
                    result.EntityType, result.Start, result.End);
                continue;
            }

            entities.Add(new DetectedEntity(result.EntityType, EntityCategories.Pii, start, end, result.Score, Name));
        }

        return entities;
    }

    private static string Truncate(string value) => value.Length <= 500 ? value : value[..500] + "...";
}
