using System.Text.RegularExpressions;
using Aegis.Contracts.Security;

namespace Aegis.Security.SecretsDetection;

/// <summary>
/// In-process detection of credentials and key material. Runs locally (no network), so secrets are caught even
/// before Presidio is consulted and even when it is down. Patterns favour well-known, prefix-anchored token formats
/// to keep false positives low; generic "password = ..." assignments are included at a lower score.
/// </summary>
public sealed class SecretPatternDetector : IContentDetector
{
    public const string ComponentName = "secret-patterns";

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    // When a pattern has a named group "secret", only that group is the reported span (the value, not the label).
    private static readonly SecretPattern[] Patterns =
    [
        new("PRIVATE_KEY", @"-----BEGIN (?:[A-Z0-9]+ )*PRIVATE KEY(?: BLOCK)?-----", 0.99),
        new("AWS_ACCESS_KEY_ID", @"\b(?:AKIA|ASIA|ABIA|ACCA)[0-9A-Z]{16}\b", 0.95),
        new("AWS_SECRET_ACCESS_KEY",
            @"(?i)aws.{0,20}?(?:secret|private).{0,20}?['""]?\s*[:=]\s*['""]?(?<secret>[A-Za-z0-9/+=]{40})(?![A-Za-z0-9/+=])",
            0.9),
        new("GITHUB_TOKEN", @"\b(?:gh[pousr]_[A-Za-z0-9]{36,255}|github_pat_[A-Za-z0-9_]{22,255})\b", 0.99),
        new("ANTHROPIC_API_KEY", @"\bsk-ant-[A-Za-z0-9_-]{20,}", 0.99),
        new("OPENAI_API_KEY", @"\bsk-(?!ant-)(?:proj-|svcacct-|admin-)?[A-Za-z0-9_-]{20,}", 0.9),
        new("STRIPE_SECRET_KEY", @"\b(?:sk|rk)_(?:live|test)_[A-Za-z0-9]{16,}\b", 0.99),
        new("SLACK_TOKEN", @"\bxox[abposr]-[A-Za-z0-9-]{10,}", 0.99),
        new("GOOGLE_API_KEY", @"\bAIza[0-9A-Za-z_-]{35}(?![0-9A-Za-z_-])", 0.95),
        new("AEGIS_API_KEY", @"\baeg_[A-Za-z0-9]{32,}\b", 0.99),
        new("JWT", @"\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}", 0.9),
        new("URI_CREDENTIALS", @"\b[a-zA-Z][a-zA-Z0-9+.-]*://[^\s:/?#@]+:(?<secret>[^\s/?#@]{3,})@", 0.9),
        new("PASSWORD_ASSIGNMENT",
            @"(?i)\b(?:password|passwd|pwd|client[_-]?secret|api[_-]?key|access[_-]?token)\s*[:=]\s*['""]?(?<secret>[^\s'"";,]{6,})",
            0.7),
    ];

    public string Name => ComponentName;

    public Task<IReadOnlyList<DetectedEntity>> DetectAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(text))
        {
            return Task.FromResult<IReadOnlyList<DetectedEntity>>([]);
        }

        var entities = new List<DetectedEntity>();
        foreach (var pattern in Patterns)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                foreach (Match match in pattern.Regex.Matches(text))
                {
                    var group = match.Groups["secret"];
                    var span = group.Success ? (Capture)group : match;
                    entities.Add(new DetectedEntity(pattern.Type, EntityCategories.Secret, span.Index,
                        span.Index + span.Length, pattern.Score, Name));
                }
            }
            catch (RegexMatchTimeoutException ex)
            {
                // Pathological input: refuse to guess.
                throw new GuardrailUnavailableException(Name, $"Secret scan timed out on pattern {pattern.Type}.", ex);
            }
        }

        return Task.FromResult<IReadOnlyList<DetectedEntity>>(entities);
    }

    private sealed class SecretPattern(string type, string pattern, double score)
    {
        public string Type { get; } = type;

        public double Score { get; } = score;

        public Regex Regex { get; } =
            new(pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, MatchTimeout);
    }
}
