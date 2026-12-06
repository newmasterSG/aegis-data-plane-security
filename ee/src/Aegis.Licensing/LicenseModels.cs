using System.Text.Json.Serialization;
using Aegis.Contracts.Editions;

namespace Aegis.Licensing;

/// <summary>
/// The signed content of a license token: a compact JWS (<c>header.payload.signature</c>, ES256). Shared with the
/// license server, which writes it.
/// </summary>
public sealed record LicenseClaims
{
    public const string ExpectedIssuer = "aegis-license-server";

    [JsonPropertyName("iss")]
    public required string Issuer { get; init; }

    [JsonPropertyName("sub")]
    public required Guid LicenseId { get; init; }

    /// <summary>The one deployment this token is valid for.</summary>
    [JsonPropertyName("dep")]
    public required Guid DeploymentId { get; init; }

    [JsonPropertyName("customer")]
    public required string Customer { get; init; }

    [JsonPropertyName("plan")]
    public required string Plan { get; init; }

    /// <summary>See <see cref="LicenseFeature"/>. Names this build does not know are ignored.</summary>
    [JsonPropertyName("features")]
    public required IReadOnlyList<string> Features { get; init; }

    [JsonPropertyName("iat")]
    public required long IssuedAtUnix { get; init; }

    [JsonPropertyName("exp")]
    public required long ExpiresAtUnix { get; init; }

    /// <summary>End of the grace period. Signed, so a customer cannot extend it.</summary>
    [JsonPropertyName("grace")]
    public required long GraceUntilUnix { get; init; }

    [JsonIgnore]
    public DateTimeOffset IssuedAt => DateTimeOffset.FromUnixTimeSeconds(IssuedAtUnix);

    [JsonIgnore]
    public DateTimeOffset ExpiresAt => DateTimeOffset.FromUnixTimeSeconds(ExpiresAtUnix);

    [JsonIgnore]
    public DateTimeOffset GraceUntil => DateTimeOffset.FromUnixTimeSeconds(GraceUntilUnix);
}

public sealed record LicenseHeader
{
    public const string RequiredAlgorithm = "ES256";
    public const string RequiredType = "aegis-license+jws";

    [JsonPropertyName("alg")]
    public required string Algorithm { get; init; }

    [JsonPropertyName("typ")]
    public required string Type { get; init; }

    [JsonPropertyName("kid")]
    public required string KeyId { get; init; }
}

[JsonSerializable(typeof(LicenseClaims))]
[JsonSerializable(typeof(LicenseHeader))]
public sealed partial class LicenseJsonContext : JsonSerializerContext;

public enum LicenseStatus
{
    /// <summary>The license state has not been read from the database yet.</summary>
    NotLoaded,

    /// <summary>No license is installed: Aegis Community.</summary>
    Missing,

    /// <summary>A token is installed but does not verify (signature, issuer, deployment, ...).</summary>
    Invalid,

    Valid,

    /// <summary>Past its expiry but inside the signed grace period: everything still works.</summary>
    Grace,

    /// <summary>Back to Aegis Community.</summary>
    Expired,
}

/// <summary>The license as of now. <see cref="Claims"/> is only set for tokens that verified.</summary>
public sealed record LicenseSnapshot(LicenseStatus Status, Guid? DeploymentId, LicenseClaims? Claims, string? Error)
{
    public const string Community = "community";

    /// <summary>The plan in force. Without a usable license that is Community.</summary>
    public string Edition => Status is LicenseStatus.Valid or LicenseStatus.Grace ? Claims!.Plan : Community;
}

public enum LicenseDecision
{
    Allowed,

    /// <summary>Not known yet; try again (503).</summary>
    Unavailable,

    /// <summary>Not part of the edition in force (403 <c>feature_not_licensed</c>).</summary>
    FeatureNotLicensed,
}

/// <summary>A refused <see cref="LicenseDecision"/> as an HTTP error.</summary>
public static class LicenseRefusal
{
    public static EditionRefusal Unavailable { get; } =
        new(503, "license_unavailable", "The license has not been loaded yet. Try again shortly.");

    public static EditionRefusal? For(LicenseDecision decision, string feature) => decision switch
    {
        LicenseDecision.Allowed => null,
        LicenseDecision.Unavailable => Unavailable,
        _ => new(403, EditionRefusal.NotLicensed, $"'{feature}' requires {LicenseFeature.EditionOf(feature)}."),
    };
}

/// <summary>Result of <see cref="LicenseValidator.Validate"/>: verified claims, or why not.</summary>
public sealed record LicenseValidation(LicenseClaims? Claims, string? Error);
