using System.ComponentModel.DataAnnotations;

namespace Aegis.Providers.Vllm;

public sealed class VllmOptions
{
    public const string SectionName = "Aegis:Providers:Vllm";

    /// <summary>Off by default: vLLM needs a CUDA/ROCm GPU host.</summary>
    public bool Enabled { get; set; }

    [Required, Url]
    public string BaseUrl { get; set; } = "http://localhost:8000";

    /// <summary>Matches vLLM's <c>--api-key</c>. Sent as a bearer token when set. Keep it in user-secrets or env vars.</summary>
    public string? ApiKey { get; set; }

    [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromMinutes(5);
}
