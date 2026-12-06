using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Aegis.Licensing;

/// <summary>
/// How this deployment gets its license. With <see cref="LicenseKey"/> it fetches and renews a token from the license
/// server. Without it (air-gapped), an administrator installs a token through <c>PUT /v1/admin/license</c>.
/// </summary>
public sealed class LicenseOptions
{
    public const string SectionName = "Aegis:Licensing";

    public string? ServerUrl { get; set; }

    /// <summary>The <c>aegl_...</c> key from the purchase. A secret: use user-secrets or environment variables.</summary>
    public string? LicenseKey { get; set; }

    /// <summary>How often to renew the token online.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How soon to try again after a failed renewal.</summary>
    [Range(typeof(TimeSpan), "00:00:10", "1.00:00:00")]
    public TimeSpan RetryInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How often to re-read the database, to pick up a token another replica installed.</summary>
    [Range(typeof(TimeSpan), "00:00:05", "01:00:00")]
    public TimeSpan ReloadInterval { get; set; } = TimeSpan.FromMinutes(1);

    [Range(typeof(TimeSpan), "00:00:01", "00:02:00")]
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Debug builds in the Development environment only: run fully licensed when no license is installed. Release
    /// builds do not contain the code that reads this.
    /// </summary>
    public bool DevelopmentLicense { get; set; }

    public bool IsOnline => !string.IsNullOrWhiteSpace(LicenseKey);
}

internal sealed class LicenseOptionsValidator : IValidateOptions<LicenseOptions>
{
    public ValidateOptionsResult Validate(string? name, LicenseOptions options)
    {
        if (!options.IsOnline)
        {
            return ValidateOptionsResult.Success;
        }

        if (!Uri.TryCreate(options.ServerUrl, UriKind.Absolute, out var url))
        {
            return ValidateOptionsResult.Fail($"{LicenseOptions.SectionName}:ServerUrl must be set to use a license key.");
        }

        // The license key is a credential.
        return url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"{LicenseOptions.SectionName}:ServerUrl must use https.");
    }
}
