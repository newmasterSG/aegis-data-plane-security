using System.Text.Json.Serialization;

namespace Aegis.Security.PiiDetection;

// Presidio Analyzer REST API (POST /analyze). https://microsoft.github.io/presidio/api-docs/api-docs.html

internal sealed record PresidioAnalyzeRequest(
    string Text,
    string Language,
    double ScoreThreshold,
    IReadOnlyList<string> Entities);

/// <summary><see cref="Start"/>/<see cref="End"/> are Python string indices, i.e. Unicode code points.</summary>
internal sealed record PresidioRecognizerResult(string EntityType, int Start, int End, double Score);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(PresidioAnalyzeRequest))]
[JsonSerializable(typeof(List<PresidioRecognizerResult>))]
internal sealed partial class PresidioJsonContext : JsonSerializerContext;
