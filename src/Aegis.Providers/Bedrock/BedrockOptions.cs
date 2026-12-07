using System.ComponentModel.DataAnnotations;

namespace Aegis.Providers.Bedrock;

/// <summary>
/// Amazon Bedrock through the Converse API. Credentials, in this order: <see cref="ApiKey"/> (a Bedrock API key), the
/// AWS <see cref="Profile"/>, or the AWS SDK default chain (environment, web identity / IRSA, ECS task role, EC2
/// instance profile, SSO, shared config).
/// </summary>
public sealed class BedrockOptions
{
    public const string SectionName = "Aegis:Providers:Bedrock";

    /// <summary>Off by default: it sends prompts to AWS.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// The AWS region the prompts are processed in, e.g. <c>eu-central-1</c>. Required, with no fallback to
    /// <c>AWS_REGION</c>: where data goes is a deliberate choice. Cross-region inference profiles
    /// (<c>eu.anthropic...</c>, <c>us.anthropic...</c>) may still move a request to another region within their
    /// geography.
    /// </summary>
    [Required, RegularExpression("^[a-z]{2}(-[a-z]+)+-[0-9]+$", ErrorMessage = "Region must look like 'eu-central-1'.")]
    public string Region { get; set; } = "";

    /// <summary>
    /// The Bedrock runtime endpoint, e.g. a VPC interface endpoint or a FIPS endpoint. Empty:
    /// <c>https://bedrock-runtime.{Region}.amazonaws.com</c>.
    /// </summary>
    [Url]
    public string? BaseUrl { get; set; }

    /// <summary>
    /// The Bedrock control-plane endpoint, used for health and model listing (<c>ListFoundationModels</c>). Empty:
    /// <c>https://bedrock.{Region}.amazonaws.com</c>.
    /// </summary>
    [Url]
    public string? ControlPlaneUrl { get; set; }

    /// <summary>
    /// A Bedrock API key, sent as a bearer token instead of signing with AWS credentials. Keep it in user-secrets, env
    /// vars or a vault. Prefer IAM roles in production: they rotate on their own.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>A named profile from the shared AWS config/credentials files. Empty: the default credential chain.</summary>
    public string? Profile { get; set; }

    [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromMinutes(5);

    internal Uri RuntimeAddress => Address(BaseUrl, "bedrock-runtime");

    internal Uri ControlPlaneAddress => Address(ControlPlaneUrl, "bedrock");

    private Uri Address(string? configured, string endpointPrefix)
    {
        var url = string.IsNullOrWhiteSpace(configured)
            ? $"https://{endpointPrefix}.{Region}.{(Region.StartsWith("cn-", StringComparison.Ordinal) ? "amazonaws.com.cn" : "amazonaws.com")}"
            : configured;
        return new Uri(url.EndsWith('/') ? url : url + "/", UriKind.Absolute);
    }
}
