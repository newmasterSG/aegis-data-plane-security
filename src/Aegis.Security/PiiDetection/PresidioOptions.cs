using System.ComponentModel.DataAnnotations;

namespace Aegis.Security.PiiDetection;

public sealed class PresidioOptions
{
    public const string SectionName = "Aegis:Security:Presidio";

    /// <summary>
    /// The PII types requested from Presidio when <see cref="Entities"/> is not configured. Deliberately excludes
    /// noisy types (DATE_TIME, NRP, URL, LOCATION) that would pseudonymize ordinary words like "tomorrow".
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultEntities =
    [
        "PERSON",
        "EMAIL_ADDRESS",
        "PHONE_NUMBER",
        "CREDIT_CARD",
        "IBAN_CODE",
        "IP_ADDRESS",
        "CRYPTO",
        "US_SSN",
        "US_BANK_NUMBER",
        "US_PASSPORT",
        "US_DRIVER_LICENSE",
        "US_ITIN",
        "UK_NHS",
        "MEDICAL_LICENSE",
    ];

    /// <summary>When false, only in-process detectors (secrets) run. Use only for local development.</summary>
    public bool Enabled { get; set; } = true;

    [Required, Url]
    public string BaseUrl { get; set; } = "http://localhost:5002";

    [Required]
    public string Language { get; set; } = "en";

    /// <summary>Findings below this confidence are ignored.</summary>
    [Range(0.0, 1.0)]
    public double ScoreThreshold { get; set; } = 0.5;

    /// <summary>
    /// Entity types to request. An array (not a list with defaults) so configuration replaces rather than appends.
    /// </summary>
    public string[]? Entities { get; set; }

    [Range(typeof(TimeSpan), "00:00:00.100", "00:01:00")]
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);
}
