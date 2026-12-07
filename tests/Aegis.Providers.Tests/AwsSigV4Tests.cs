using System.Net.Http.Headers;
using System.Text;
using Aegis.Providers.Bedrock;

namespace Aegis.Providers.Tests;

/// <summary>
/// Vectors from the AWS Signature Version 4 test suite (aws-sig-v4-test-suite): same credentials, time, region and
/// service as the published cases, so the expected signatures are AWS's, not ours.
/// </summary>
public sealed class AwsSigV4Tests
{
    private static readonly AwsCredentials SuiteCredentials = new("AKIDEXAMPLE", "wJalrXUtnFEMI/K7MDENG+bPxRfiCYEXAMPLEKEY");
    private static readonly DateTimeOffset SuiteTime = new(2015, 8, 30, 12, 36, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("GET", "/", "5fa00fa31553b73ebf1942676e86291e8372ff2a2260956d9b8aae1d763fbf31")] // get-vanilla
    [InlineData("POST", "/", "5da7c1a2acd57cee7505fc6676e4e544621c30862966e37dddb68e92efbe5d6b")] // post-vanilla
    [InlineData("GET", "/?Param2=value2&Param1=value1", "b97d918cfa904a5beff61c982a1b6f458b799221646efd99d3219ec94cdf2500")] // get-vanilla-query-order-key-case
    public void Matches_the_aws_test_suite(string method, string pathAndQuery, string signature)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), "https://example.amazonaws.com" + pathAndQuery);

        AwsSigV4.Sign(request, [], SuiteCredentials, "us-east-1", "service", SuiteTime);

        Assert.Equal(
            $"AWS4-HMAC-SHA256 Credential=AKIDEXAMPLE/20150830/us-east-1/service/aws4_request, SignedHeaders=host;x-amz-date, Signature={signature}",
            request.Headers.Authorization!.ToString());
        Assert.Equal("20150830T123600Z", request.Headers.GetValues("x-amz-date").Single());
        Assert.Equal("example.amazonaws.com", request.Headers.Host);
    }

    [Fact]
    public void Content_type_and_body_are_signed()
    {
        // post-x-www-form-urlencoded
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://example.amazonaws.com/")
        {
            Content = new ByteArrayContent("Param1=value1"u8.ToArray()),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");

        AwsSigV4.Sign(request, "Param1=value1"u8, SuiteCredentials, "us-east-1", "service", SuiteTime);

        Assert.EndsWith(
            "SignedHeaders=content-type;host;x-amz-date, Signature=ff11897932ad3f4e8b18135d722051e5ac45fc38421b1da7b9d196a0fe09473a",
            request.Headers.Authorization!.ToString());
    }

    [Fact]
    public void Temporary_credentials_send_and_sign_the_session_token()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://example.amazonaws.com/");

        AwsSigV4.Sign(request, [], new AwsCredentials("ASIAEXAMPLE", "secret", "session-token"), "us-east-1", "service", SuiteTime);

        Assert.Equal("session-token", request.Headers.GetValues("x-amz-security-token").Single());
        Assert.Contains("SignedHeaders=host;x-amz-date;x-amz-security-token,", request.Headers.Authorization!.ToString());
    }

    [Fact]
    public void Escaped_path_segments_are_encoded_again()
    {
        var modelId = "arn:aws:bedrock:eu-central-1:123456789012:inference-profile/eu.anthropic.claude-sonnet-4-5-20250929-v1:0";
        var uri = new Uri("https://bedrock-runtime.eu-central-1.amazonaws.com/model/" + Uri.EscapeDataString(modelId) + "/converse");

        Assert.Equal("/model/" + Uri.EscapeDataString(modelId) + "/converse", uri.AbsolutePath); // sent as escaped
        Assert.Equal(
            "/model/arn%253Aaws%253Abedrock%253Aeu-central-1%253A123456789012%253Ainference-profile%252Feu.anthropic.claude-sonnet-4-5-20250929-v1%253A0/converse",
            AwsSigV4.CanonicalPath(uri));
    }

    [Fact]
    public void Non_default_port_is_part_of_the_signed_host()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:4566/");

        AwsSigV4.Sign(request, Encoding.UTF8.GetBytes(""), SuiteCredentials, "us-east-1", "bedrock", SuiteTime);

        Assert.Equal("127.0.0.1:4566", request.Headers.Host);
    }
}
