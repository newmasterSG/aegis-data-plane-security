using System.Net;
using System.Text.Json;
using Aegis.Contracts.Security;
using Aegis.Security.PiiDetection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Aegis.Security.Tests;

public sealed class PresidioPiiDetectorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PresidioPiiDetector Create(FakeHttpMessageHandler handler, PresidioOptions? options = null) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://presidio.test/") },
            Options.Create(options ?? new PresidioOptions()),
            NullLogger<PresidioPiiDetector>.Instance);

    [Fact]
    public async Task Sends_analyze_request_and_maps_results()
    {
        const string text = "Contact Alice Smith at alice@acme.com";
        var handler = FakeHttpMessageHandler.Json("""
            [
              {"entity_type":"PERSON","start":8,"end":19,"score":0.85,"analysis_explanation":null},
              {"entity_type":"EMAIL_ADDRESS","start":23,"end":37,"score":1.0}
            ]
            """);

        var entities = await Create(handler).DetectAsync(text, Ct);

        Assert.Equal(["Alice Smith", "alice@acme.com"], entities.Select(e => text[e.Start..e.End]));
        Assert.All(entities, e => Assert.Equal(EntityCategories.Pii, e.Category));
        Assert.Equal(["PERSON", "EMAIL_ADDRESS"], entities.Select(e => e.Type));

        Assert.Equal("http://presidio.test/analyze", handler.LastRequest.Uri.ToString());
        using var body = JsonDocument.Parse(handler.LastRequest.Body!);
        Assert.Equal(text, body.RootElement.GetProperty("text").GetString());
        Assert.Equal("en", body.RootElement.GetProperty("language").GetString());
        Assert.Equal(0.5, body.RootElement.GetProperty("score_threshold").GetDouble());
        var requested = body.RootElement.GetProperty("entities").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("PERSON", requested);
        Assert.DoesNotContain("DATE_TIME", requested); // too noisy to pseudonymize by default
    }

    [Fact]
    public async Task Configured_entities_replace_the_defaults()
    {
        var handler = FakeHttpMessageHandler.Json("[]");

        await Create(handler, new PresidioOptions { Entities = ["IBAN_CODE"] }).DetectAsync("x y z", Ct);

        using var body = JsonDocument.Parse(handler.LastRequest.Body!);
        Assert.Equal(["IBAN_CODE"], body.RootElement.GetProperty("entities").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Converts_python_code_point_offsets_to_utf16_after_emoji()
    {
        // Presidio counts the emoji as 1 character; .NET counts it as 2 UTF-16 units.
        const string text = "😀😀 Bob called";
        var handler = FakeHttpMessageHandler.Json("""[{"entity_type":"PERSON","start":3,"end":6,"score":0.85}]""");

        var entity = Assert.Single(await Create(handler).DetectAsync(text, Ct));

        Assert.Equal("Bob", text[entity.Start..entity.End]);
    }

    [Fact]
    public async Task Ignores_out_of_range_spans()
    {
        var handler = FakeHttpMessageHandler.Json("""[{"entity_type":"PERSON","start":2,"end":99,"score":0.9}]""");

        Assert.Empty(await Create(handler).DetectAsync("short", Ct));
    }

    [Fact]
    public async Task Blank_text_does_not_call_presidio()
    {
        var handler = FakeHttpMessageHandler.Json("[]");

        Assert.Empty(await Create(handler).DetectAsync("   ", Ct));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task Error_status_fails_closed(HttpStatusCode status)
    {
        var handler = FakeHttpMessageHandler.Json("""{"error":"boom"}""", status);

        var ex = await Assert.ThrowsAsync<GuardrailUnavailableException>(() => Create(handler).DetectAsync("Alice", Ct));
        Assert.Equal("presidio", ex.Component);
    }

    [Fact]
    public async Task Unreachable_presidio_fails_closed()
    {
        var handler = FakeHttpMessageHandler.Throws(new HttpRequestException("connection refused"));

        await Assert.ThrowsAsync<GuardrailUnavailableException>(() => Create(handler).DetectAsync("Alice", Ct));
    }

    [Fact]
    public async Task Malformed_response_fails_closed()
    {
        var handler = FakeHttpMessageHandler.Json("""{"not":"a list"}""");

        await Assert.ThrowsAsync<GuardrailUnavailableException>(() => Create(handler).DetectAsync("Alice", Ct));
    }
}
