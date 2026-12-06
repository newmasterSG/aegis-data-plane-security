using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aegis.Licensing;

/// <param name="Token">A new license token (untrusted until verified), or <c>null</c> if the server refused.</param>
/// <param name="ErrorCode">Why the server refused, e.g. <c>license_revoked</c>.</param>
public sealed record LicenseServerReply(string? Token, string? ErrorCode);

/// <summary>Exchanges the license key for a token. Sends the key and the deployment id, nothing else.</summary>
public sealed class LicenseServerClient(HttpClient http)
{
    /// <summary>The vendor withdrew the license: the installed token is dropped at once.</summary>
    public const string RevokedCode = "license_revoked";

    public const int MaxResponseBytes = 64 * 1024;

    /// <exception cref="HttpRequestException">The server is unreachable or did not give a license answer.</exception>
    public async Task<LicenseServerReply> RequestTokenAsync(string licenseKey, Guid deploymentId, CancellationToken cancellationToken)
    {
        using var response = await http
            .PostAsJsonAsync("v1/licenses/token", new TokenRequest(licenseKey, deploymentId), LicenseServerJsonContext.Default.TokenRequest, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            if (response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadFromJsonAsync(LicenseServerJsonContext.Default.TokenResponse, cancellationToken).ConfigureAwait(false);
                return body?.Token is { } token
                    ? new LicenseServerReply(token, null)
                    : throw new HttpRequestException("The license server's answer contains no token.");
            }

            // Only a 403 with a code is a decision about the license. Anything else (proxy page, rate limit, outage) is not.
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                var body = await response.Content.ReadFromJsonAsync(LicenseServerJsonContext.Default.ErrorResponse, cancellationToken).ConfigureAwait(false);
                if (body?.Error?.Code is { Length: > 0 and <= 64 } code)
                {
                    return new LicenseServerReply(null, code);
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw new HttpRequestException("The license server's answer is not valid JSON.", ex);
        }

        throw new HttpRequestException($"The license server returned status {(int)response.StatusCode}.");
    }

    internal sealed record TokenRequest(string LicenseKey, Guid DeploymentId);

    internal sealed record TokenResponse(string? Token);

    internal sealed record ErrorResponse(ErrorBody? Error);

    internal sealed record ErrorBody(string? Code);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(LicenseServerClient.TokenRequest))]
[JsonSerializable(typeof(LicenseServerClient.TokenResponse))]
[JsonSerializable(typeof(LicenseServerClient.ErrorResponse))]
internal sealed partial class LicenseServerJsonContext : JsonSerializerContext;
