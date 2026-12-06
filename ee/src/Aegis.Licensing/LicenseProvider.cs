using Aegis.Contracts.Licensing;

namespace Aegis.Licensing;

/// <summary>Answers "is this paid feature licensed right now?" from memory; safe to call on every request.</summary>
public interface ILicenseProvider
{
    LicenseSnapshot Current { get; }

    /// <param name="feature">One of <see cref="LicenseFeature"/>.</param>
    LicenseDecision Check(string feature);
}

/// <summary>Holds the verified license. Fed by <see cref="LicenseSynchronizer"/>; no paid feature until then.</summary>
public sealed class LicenseProvider : ILicenseProvider
{
    private static readonly LicenseSnapshot NotLoaded = new(LicenseStatus.NotLoaded, null, null, null);

    private readonly LicenseValidator _validator;
    private readonly TimeProvider _timeProvider;
    private readonly bool _useDevelopmentLicense;
    private volatile LicenseSnapshot _loaded = NotLoaded;

    internal LicenseProvider(LicenseValidator validator, TimeProvider timeProvider, bool useDevelopmentLicense = false)
    {
        _validator = validator;
        _timeProvider = timeProvider;
        _useDevelopmentLicense = useDevelopmentLicense;
    }

    /// <summary>Expiry is evaluated on every read, so a license lapses on time even if nothing reloads it.</summary>
    public LicenseSnapshot Current
    {
        get
        {
            var loaded = _loaded;
            return loaded.Claims is { } claims
                ? loaded with { Status = LicenseValidator.StatusAt(claims, _timeProvider.GetUtcNow()) }
                : loaded;
        }
    }

    public LicenseDecision Check(string feature)
    {
        var current = Current;
        return current.Status switch
        {
            LicenseStatus.NotLoaded => LicenseDecision.Unavailable,
            LicenseStatus.Valid or LicenseStatus.Grace => current.Claims!.Features.Contains(feature, StringComparer.Ordinal)
                ? LicenseDecision.Allowed
                : LicenseDecision.FeatureNotLicensed,
            _ => LicenseDecision.FeatureNotLicensed, // Community
        };
    }

    internal LicenseValidation Validate(string token, Guid deploymentId) =>
        _validator.Validate(token, deploymentId, _timeProvider.GetUtcNow());

    internal void Apply(StoredLicense stored)
    {
        if (stored.Token is null)
        {
            _loaded = _useDevelopmentLicense
                ? new LicenseSnapshot(LicenseStatus.Valid, stored.DeploymentId, DevelopmentClaims(stored.DeploymentId), null)
                : new LicenseSnapshot(LicenseStatus.Missing, stored.DeploymentId, null, null);
            return;
        }

        var validation = Validate(stored.Token, stored.DeploymentId);
        _loaded = validation.Claims is { } claims
            ? new LicenseSnapshot(LicenseStatus.Valid, stored.DeploymentId, claims, null)
            : new LicenseSnapshot(LicenseStatus.Invalid, stored.DeploymentId, null, validation.Error);
    }

    private LicenseClaims DevelopmentClaims(Guid deploymentId)
    {
        var now = _timeProvider.GetUtcNow();
        var until = now.AddDays(1).ToUnixTimeSeconds(); // renewed on every reload
        return new LicenseClaims
        {
            Issuer = "development",
            LicenseId = Guid.Empty,
            DeploymentId = deploymentId,
            Customer = "Development",
            Plan = "development",
            Features = [.. LicenseFeature.All],
            IssuedAtUnix = now.ToUnixTimeSeconds(),
            ExpiresAtUnix = until,
            GraceUntilUnix = until,
        };
    }
}
