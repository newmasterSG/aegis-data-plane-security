using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aegis.Contracts.Licensing;
using Aegis.Contracts.Security;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Aegis.Licensing.Tests;

internal sealed class ManualTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Stands in for the license server's signing side, including ways to get it wrong.</summary>
internal sealed class TestSigner : IDisposable
{
    public const string Kid = "test-1";

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public TrustedLicenseKeys Trusted => new([KeyValuePair.Create(Kid, _key.ExportSubjectPublicKeyInfoPem())]);

    public string PublicPem => _key.ExportSubjectPublicKeyInfoPem();

    public string PrivatePem => _key.ExportPkcs8PrivateKeyPem();

    public string Sign(LicenseClaims claims, string alg = "ES256", string typ = "aegis-license+jws", string kid = Kid) =>
        SignRaw(JsonSerializer.Serialize(claims), alg, typ, kid);

    public string SignRaw(string payload, string alg = "ES256", string typ = "aegis-license+jws", string kid = Kid)
    {
        var header = new JsonObject { ["alg"] = alg, ["typ"] = typ, ["kid"] = kid }.ToJsonString();
        var input = $"{Encode(header)}.{Encode(payload)}";
        var signature = _key.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"{input}.{Base64Url.EncodeToString(signature)}";
    }

    public static string Encode(string text) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(text));

    public void Dispose() => _key.Dispose();
}

internal static class TestLicense
{
    public static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    public static readonly Guid Deployment = Guid.Parse("6d7a9c1e-0000-4000-8000-000000000001");

    /// <summary>Valid for 14 days, then 7 days of grace.</summary>
    public static LicenseClaims Claims(params string[] features) => new()
    {
        Issuer = LicenseClaims.ExpectedIssuer,
        LicenseId = Guid.Parse("6d7a9c1e-0000-4000-8000-0000000000ff"),
        DeploymentId = Deployment,
        Customer = "Acme",
        Plan = "enterprise",
        Features = features.Length > 0 ? features : [.. LicenseFeature.All],
        IssuedAtUnix = Now.ToUnixTimeSeconds(),
        ExpiresAtUnix = Now.AddDays(14).ToUnixTimeSeconds(),
        GraceUntilUnix = Now.AddDays(21).ToUnixTimeSeconds(),
    };
}

internal sealed class InMemoryLicenseStore : ILicenseStore
{
    public string? Token { get; set; }

    public int Saves { get; private set; }

    public string? Administrator { get; private set; }

    public Task<StoredLicense> GetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new StoredLicense(TestLicense.Deployment, Token));

    public Task SaveTokenAsync(string? token, CancellationToken cancellationToken = default)
    {
        Token = token;
        Saves++;
        return Task.CompletedTask;
    }

    public Task<string> ClaimAdministratorAsync(string administrator, CancellationToken cancellationToken = default) =>
        Task.FromResult(Administrator ??= administrator);

    public Task ResetAdministratorAsync(CancellationToken cancellationToken = default)
    {
        Administrator = null;
        return Task.CompletedTask;
    }
}

internal sealed class RecordingSink : ISecurityEventSink
{
    public List<SecurityEvent> Events { get; } = [];

    public void Publish(SecurityEvent securityEvent) => Events.Add(securityEvent);
}

internal sealed class FakeServer(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<(string Path, string Body)> Requests { get; } = [];

    public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = respond;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add((request.RequestUri!.AbsolutePath, await request.Content!.ReadAsStringAsync(cancellationToken)));
        return Respond(request);
    }
}

internal sealed class TestEnvironment : IHostEnvironment
{
    public string EnvironmentName { get; set; } = Environments.Production;

    public string ApplicationName { get; set; } = "Aegis.Licensing.Tests";

    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
