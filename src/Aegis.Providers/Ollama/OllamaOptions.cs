using System.ComponentModel.DataAnnotations;

namespace Aegis.Providers.Ollama;

public sealed class OllamaOptions
{
    public const string SectionName = "Aegis:Providers:Ollama";

    public bool Enabled { get; set; } = true;

    [Required, Url]
    public string BaseUrl { get; set; } = "http://localhost:11434";

    /// <summary>Time allowed until response headers arrive. Generous by default: CPU inference and cold model loads are slow.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromMinutes(5);
}
