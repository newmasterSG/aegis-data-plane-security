using System.Security.Cryptography;

namespace Aegis.Licensing.Tests;

public sealed class LicenseValidatorTests : IDisposable
{
    private readonly TestSigner _signer = new();

    public void Dispose() => _signer.Dispose();

    private LicenseValidation Validate(string? token, Guid? deployment = null, DateTimeOffset? now = null) =>
        new LicenseValidator(_signer.Trusted).Validate(token, deployment ?? TestLicense.Deployment, now ?? TestLicense.Now);

    private void AssertRejected(string? token, string reason)
    {
        var result = Validate(token);
        Assert.Null(result.Claims);
        Assert.Contains(reason, result.Error);
    }

    [Fact]
    public void Genuine_license_is_accepted()
    {
        var result = Validate(_signer.Sign(TestLicense.Claims(LicenseFeature.AdvancedPolicies)));

        Assert.Null(result.Error);
        Assert.Equal("Acme", result.Claims!.Customer);
        Assert.Equal([LicenseFeature.AdvancedPolicies], result.Claims.Features);
        Assert.Equal(TestLicense.Now.AddDays(14), result.Claims.ExpiresAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a token")]
    [InlineData("a.b")]
    [InlineData("a.b.c.d")]
    [InlineData("!!!.???.###")]
    [InlineData("..")]
    [InlineData("bnVsbA.bnVsbA.bnVsbA")] // "null" three times
    public void Garbage_is_rejected_without_throwing(string? token) => Assert.Null(Validate(token).Claims);

    [Fact]
    public void Oversized_token_is_rejected() => AssertRejected(new string('a', LicenseValidator.MaxTokenLength + 1), "too long");

    [Fact]
    public void Changing_any_part_of_the_payload_breaks_the_signature()
    {
        var parts = _signer.Sign(TestLicense.Claims(LicenseFeature.AdvancedPolicies)).Split('.');
        var forged = System.Text.Json.JsonSerializer.Serialize(TestLicense.Claims());

        AssertRejected($"{parts[0]}.{TestSigner.Encode(forged)}.{parts[2]}", "trusted key");
    }

    [Fact]
    public void A_key_that_is_not_embedded_cannot_sign_licenses()
    {
        using var attacker = new TestSigner();
        AssertRejected(attacker.Sign(TestLicense.Claims()), "trusted key");
        AssertRejected(_signer.Sign(TestLicense.Claims(), kid: "other"), "trusted key");
    }

    [Theory]
    [InlineData("none")]
    [InlineData("HS256")]
    [InlineData("es256")]
    public void Only_the_pinned_algorithm_is_accepted(string alg) =>
        AssertRejected(_signer.Sign(TestLicense.Claims(), alg: alg), "unsupported");

    [Fact]
    public void Unsigned_token_is_rejected()
    {
        var parts = _signer.Sign(TestLicense.Claims()).Split('.');
        AssertRejected($"{parts[0]}.{parts[1]}.", "trusted key");
    }

    [Fact]
    public void Other_tokens_signed_by_the_same_key_are_not_licenses() =>
        AssertRejected(_signer.Sign(TestLicense.Claims(), typ: "JWT"), "unsupported");

    [Fact]
    public void License_of_another_deployment_is_rejected()
    {
        var result = Validate(_signer.Sign(TestLicense.Claims()), deployment: Guid.NewGuid());
        Assert.Contains("different deployment", result.Error);
    }

    [Fact]
    public void Wrong_issuer_and_missing_claims_are_rejected()
    {
        AssertRejected(_signer.Sign(TestLicense.Claims() with { Issuer = "someone-else" }), "issuer");
        AssertRejected(_signer.SignRaw("""{"iss":"aegis-license-server"}"""), "malformed");
        AssertRejected(_signer.SignRaw("null"), "missing claims");
    }

    [Fact]
    public void Clock_set_back_before_issue_is_detected_but_small_skew_is_tolerated()
    {
        var token = _signer.Sign(TestLicense.Claims());

        Assert.Contains("clock", Validate(token, now: TestLicense.Now.AddDays(-1)).Error);
        Assert.NotNull(Validate(token, now: TestLicense.Now.AddMinutes(-4)).Claims);
    }

    [Fact]
    public void Inconsistent_or_absurd_dates_are_rejected()
    {
        var claims = TestLicense.Claims();
        AssertRejected(_signer.Sign(claims with { ExpiresAtUnix = claims.IssuedAtUnix }), "dates");
        AssertRejected(_signer.Sign(claims with { GraceUntilUnix = claims.ExpiresAtUnix - 1 }), "dates");
        AssertRejected(_signer.Sign(claims with { GraceUntilUnix = long.MaxValue }), "dates");
        AssertRejected(_signer.Sign(claims with { IssuedAtUnix = -1 }), "dates");
    }

    [Fact]
    public void Status_follows_expiry_and_grace_exactly()
    {
        var claims = TestLicense.Claims();
        Assert.Equal(LicenseStatus.Valid, LicenseValidator.StatusAt(claims, claims.ExpiresAt.AddSeconds(-1)));
        Assert.Equal(LicenseStatus.Grace, LicenseValidator.StatusAt(claims, claims.ExpiresAt));
        Assert.Equal(LicenseStatus.Grace, LicenseValidator.StatusAt(claims, claims.GraceUntil.AddSeconds(-1)));
        Assert.Equal(LicenseStatus.Expired, LicenseValidator.StatusAt(claims, claims.GraceUntil));
    }

    [Fact]
    public void Private_keys_and_wrong_curves_are_never_trusted()
    {
        var leaked = Assert.Throws<InvalidOperationException>(() => new TrustedLicenseKeys([KeyValuePair.Create("k", _signer.PrivatePem)]));
        Assert.Contains("PRIVATE", leaked.Message);

        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Throws<InvalidOperationException>(() =>
            new TrustedLicenseKeys([KeyValuePair.Create("k", p384.ExportSubjectPublicKeyInfoPem())]));
    }

    [Fact]
    public void Embedded_keys_load() => Assert.True(TrustedLicenseKeys.FromEmbedded().Count >= 0); // throws on a bad PEM
}
