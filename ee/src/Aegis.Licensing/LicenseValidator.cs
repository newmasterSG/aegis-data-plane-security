using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace Aegis.Licensing;

/// <summary>
/// Verifies license tokens offline: signature by a trusted key, issuer, deployment binding and sane timestamps.
/// Expiry is not checked here, because it changes with time: see <see cref="StatusAt"/>.
/// </summary>
public sealed class LicenseValidator(TrustedLicenseKeys keys)
{
    public const int MaxTokenLength = 16 * 1024;

    /// <summary>How far ahead of ours the license server's clock may be.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    public LicenseValidation Validate(string? token, Guid deploymentId, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxTokenLength)
        {
            return Fail("The license token is empty or too long.");
        }

        var parts = token.Split('.');
        if (parts.Length != 3)
        {
            return Fail("The license token is malformed.");
        }

        LicenseClaims? claims;
        try
        {
            var header = JsonSerializer.Deserialize(Base64Url.DecodeFromChars(parts[0]), LicenseJsonContext.Default.LicenseHeader);

            // The algorithm is pinned; the header only gets to agree. Nothing in the payload is read before the
            // signature has been verified.
            if (header is not { Algorithm: LicenseHeader.RequiredAlgorithm, Type: LicenseHeader.RequiredType, KeyId: not null })
            {
                return Fail("The license token has an unsupported type or algorithm.");
            }

            if (!keys.Verify(header.KeyId, Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url.DecodeFromChars(parts[2])))
            {
                return Fail("The license signature is not from a trusted key.");
            }

            claims = JsonSerializer.Deserialize(Base64Url.DecodeFromChars(parts[1]), LicenseJsonContext.Default.LicenseClaims);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return Fail("The license token is malformed.");
        }

        if (claims is not { Features: not null, Plan: not null, Customer: not null, Issuer: LicenseClaims.ExpectedIssuer })
        {
            return Fail("The license has missing claims or an unexpected issuer.");
        }

        if (claims.DeploymentId != deploymentId)
        {
            return Fail("The license was issued for a different deployment.");
        }

        if (!IsTimestamp(claims.IssuedAtUnix) || !IsTimestamp(claims.ExpiresAtUnix) || !IsTimestamp(claims.GraceUntilUnix)
            || claims.ExpiresAtUnix <= claims.IssuedAtUnix || claims.GraceUntilUnix < claims.ExpiresAtUnix)
        {
            return Fail("The license has inconsistent dates.");
        }

        // Also catches a system clock set back to before the license was issued.
        return claims.IssuedAt > now + ClockSkew
            ? Fail("The license was issued in the future. Check the system clock.")
            : new LicenseValidation(claims, null);
    }

    /// <summary>License state of verified claims at a point in time.</summary>
    public static LicenseStatus StatusAt(LicenseClaims claims, DateTimeOffset now) =>
        now < claims.ExpiresAt ? LicenseStatus.Valid
        : now < claims.GraceUntil ? LicenseStatus.Grace
        : LicenseStatus.Expired;

    private static bool IsTimestamp(long unix) => unix > 0 && unix <= DateTimeOffset.MaxValue.ToUnixTimeSeconds();

    private static LicenseValidation Fail(string error) => new(null, error);
}
