using Aegis.Contracts.Security;
using Aegis.Security.ApiKeys;
using Aegis.Security.SecretsDetection;

namespace Aegis.Security.Tests;

public sealed class SecretPatternDetectorTests
{
    private static readonly SecretPatternDetector Detector = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Shapes only: these are documentation examples or made-up values, not live credentials.
    public static TheoryData<string, string, string> Secrets => new()
    {
        { "key: AKIAIOSFODNN7EXAMPLE", "AWS_ACCESS_KEY_ID", "AKIAIOSFODNN7EXAMPLE" },
        { "aws_secret_access_key = wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", "AWS_SECRET_ACCESS_KEY", "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY" },
        { "token ghp_aBcDeFgHiJkLmNoPqRsTuVwXyZ0123456789 here", "GITHUB_TOKEN", "ghp_aBcDeFgHiJkLmNoPqRsTuVwXyZ0123456789" },
        { "use sk-ant-api03-AbCdEfGhIjKlMnOpQrStUv_wx please", "ANTHROPIC_API_KEY", "sk-ant-api03-AbCdEfGhIjKlMnOpQrStUv_wx" },
        { "OPENAI sk-proj-abcdefghijklmnopqrstuvwxyz123456", "OPENAI_API_KEY", "sk-proj-abcdefghijklmnopqrstuvwxyz123456" },
        { "stripe sk_test_4eC39HqLyjWDarjtT1zdp7dc", "STRIPE_SECRET_KEY", "sk_test_4eC39HqLyjWDarjtT1zdp7dc" },
        { "slack xoxb-123456789012-abcdefghij", "SLACK_TOKEN", "xoxb-123456789012-abcdefghij" },
        { "maps AIzaSyA-abcdefghijklmnopqrstuvwxyz12345", "GOOGLE_API_KEY", "AIzaSyA-abcdefghijklmnopqrstuvwxyz12345" },
        { "-----BEGIN RSA PRIVATE KEY-----\nMIIEowIBAAKCAQEA", "PRIVATE_KEY", "-----BEGIN RSA PRIVATE KEY-----" },
        { "-----BEGIN OPENSSH PRIVATE KEY-----", "PRIVATE_KEY", "-----BEGIN OPENSSH PRIVATE KEY-----" },
        {
            "Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U", "JWT",
            "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U"
        },
        { "conn postgres://admin:hunter22@db.internal:5432/app", "URI_CREDENTIALS", "hunter22" },
        { "Host=db;Password=Sup3rS3cret!;Database=x", "PASSWORD_ASSIGNMENT", "Sup3rS3cret!" },
        { "client_secret: \"9f8e7d6c5b4a\"", "PASSWORD_ASSIGNMENT", "9f8e7d6c5b4a" },
    };

    [Theory]
    [MemberData(nameof(Secrets))]
    public async Task Detects_secret_and_reports_only_the_secret_value(string text, string expectedType, string expectedValue)
    {
        var entities = await Detector.DetectAsync(text, Ct);

        var hit = Assert.Single(entities, e => e.Type == expectedType);
        Assert.Equal(expectedValue, text[hit.Start..hit.End]);
        Assert.Equal(EntityCategories.Secret, hit.Category);
    }

    [Fact]
    public async Task Detects_aegis_api_keys()
    {
        var key = ApiKeyCodec.Generate().Key;

        var entities = await Detector.DetectAsync($"my key is {key}", Ct);

        Assert.Contains(entities, e => e.Type == "AEGIS_API_KEY");
    }

    [Theory]
    [InlineData("The password policy requires at least 12 characters.")]
    [InlineData("Our AWS account bill went up this month.")]
    [InlineData("A skeleton key opens many doors; ask-anything is a skill.")]
    [InlineData("Set the password: in the next dialog")]
    [InlineData("Visit https://example.com/docs for details.")]
    [InlineData("Order AKIA12 is pending.")]
    public async Task Ordinary_text_has_no_secrets(string text)
    {
        Assert.Empty(await Detector.DetectAsync(text, Ct));
    }
}
