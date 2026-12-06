using System.Net;
using System.Text;
using System.Text.Json;
using Aegis.Api.Configuration;
using Amazon;
using Amazon.Extensions.NETCore.Setup;
using Amazon.Runtime;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Security.KeyVault.Secrets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Aegis.Api.Tests;

public sealed class SecretSourcesTests
{
    private const string VaultUri = "https://aegis-test.vault.azure.net/";

    [Fact]
    public void Without_a_secrets_section_nothing_is_added()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Aegis"] = "local" });
        var before = ((IConfigurationBuilder)configuration).Sources.Count;

        configuration.AddAegisSecretSources();

        Assert.Equal(before, ((IConfigurationBuilder)configuration).Sources.Count);
        Assert.Equal("local", configuration["ConnectionStrings:Aegis"]);
    }

    [Theory]
    [InlineData("AzureKeyVault:Uri", "http://aegis.vault.azure.net/", "https")]
    [InlineData("AzureKeyVault:Uri", "not a url", "https")]
    [InlineData("AzureKeyVault:Prefix", "aegis--prod", "Prefix")]
    [InlineData("AzureKeyVault:Prefix", "aegis_prod", "Prefix")]
    [InlineData("Aws:ParameterStorePath", "aegis/prod", "'/'")]
    public void Invalid_options_stop_startup(string key, string value, string expected)
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [$"{SecretSourceOptions.SectionName}:{key}"] = value });

        var error = Assert.Throws<InvalidOperationException>(configuration.AddAegisSecretSources);

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "aegis-prod--ConnectionStrings--Aegis", true, "aegis-prod:ConnectionStrings:Aegis")]
    [InlineData("aegis-prod", "aegis-prod--ConnectionStrings--Aegis", true, "ConnectionStrings:Aegis")]
    [InlineData("aegis-prod", "AEGIS-PROD--Aegis--Licensing--LicenseKey", true, "Aegis:Licensing:LicenseKey")]
    [InlineData("aegis-prod", "aegis-staging--ConnectionStrings--Aegis", false, null)]
    [InlineData("aegis-prod", "aegis-prod-ConnectionStrings", false, null)]
    public void The_prefix_selects_and_strips(string? prefix, string secretName, bool loaded, string? key)
    {
        var manager = new SecretSources.PrefixSecretManager(prefix);

        Assert.Equal(loaded, manager.Load(new SecretProperties(secretName)));
        if (loaded)
        {
            Assert.Equal(key, manager.GetKey(new KeyVaultSecret(secretName, "value")));
        }
    }

    [Fact]
    public void Azure_key_vault_secrets_override_local_configuration()
    {
        var vault = new FakeKeyVault(new()
        {
            ["aegis-prod--ConnectionStrings--Aegis"] = "Host=vault",
            ["aegis-prod--Aegis--Licensing--LicenseKey"] = "aegl_from_vault",
            ["other-app--ConnectionStrings--Aegis"] = "Host=someone-else",
        });
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Aegis"] = "Host=local" });

        SecretSources.AddAzureKeyVault(configuration, new() { Uri = VaultUri, Prefix = "aegis-prod" }, new FakeCredential(), vault.Options);

        Assert.Equal("Host=vault", configuration["ConnectionStrings:Aegis"]);
        Assert.Equal("aegl_from_vault", configuration["Aegis:Licensing:LicenseKey"]);
        Assert.DoesNotContain(vault.SecretsRead, name => name.StartsWith("other-app", StringComparison.Ordinal)); // never fetched
        Assert.True(vault.SawToken, "the credential's token was sent to the vault");
    }

    [Fact]
    public void An_unreadable_azure_key_vault_stops_startup_with_a_hint()
    {
        var vault = new FakeKeyVault([]) { Forbidden = true };
        var configuration = new ConfigurationManager();

        var error = Assert.Throws<InvalidOperationException>(() =>
            SecretSources.AddAzureKeyVault(configuration, new() { Uri = VaultUri }, new FakeCredential(), vault.Options));

        Assert.Contains(VaultUri, error.Message, StringComparison.Ordinal);
        Assert.Contains("Key Vault Secrets User", error.Message, StringComparison.Ordinal);
        Assert.IsType<Azure.RequestFailedException>(error.InnerException); // the vault said no, not the test plumbing
        Assert.True(vault.SawToken);
    }

    [Fact]
    public async Task Aws_parameter_store_values_map_to_configuration_keys()
    {
        await using var ssm = await FakeSsm.StartAsync(new()
        {
            ["/aegis/prod/ConnectionStrings/Aegis"] = "Host=aws",
            ["/aegis/prod/Aegis/Opa/Token"] = "opa-token",
        });
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Aegis"] = "Host=local" });

        SecretSources.AddAws(configuration, new() { ParameterStorePath = "/aegis/prod" }, ssm.AwsOptions);

        Assert.Equal("Host=aws", configuration["ConnectionStrings:Aegis"]);
        Assert.Equal("opa-token", configuration["Aegis:Opa:Token"]);
    }

    [Fact]
    public async Task An_aws_secrets_manager_json_secret_is_flattened()
    {
        await using var ssm = await FakeSsm.StartAsync(new()
        {
            [SecretSources.SecretsManagerReferencePath + "aegis/prod"] =
                """{"ConnectionStrings": {"Aegis": "Host=secrets-manager"}, "Aegis": {"Licensing": {"LicenseKey": "aegl_sm"}}}""",
        });
        var configuration = new ConfigurationManager();

        SecretSources.AddAws(configuration, new() { SecretsManagerSecretId = "aegis/prod" }, ssm.AwsOptions);

        Assert.Equal("Host=secrets-manager", configuration["ConnectionStrings:Aegis"]);
        Assert.Equal("aegl_sm", configuration["Aegis:Licensing:LicenseKey"]);
    }

    [Fact]
    public async Task An_unreadable_aws_source_stops_startup_with_a_hint()
    {
        await using var ssm = await FakeSsm.StartAsync([], forbidden: true);
        var configuration = new ConfigurationManager();

        var error = Assert.Throws<InvalidOperationException>(() =>
            SecretSources.AddAws(configuration, new() { ParameterStorePath = "/aegis/prod" }, ssm.AwsOptions));

        Assert.Contains("/aegis/prod", error.Message, StringComparison.Ordinal);
        Assert.Contains("ssm:GetParametersByPath", error.Message, StringComparison.Ordinal);
        Assert.Contains("not authorized", error.Message, StringComparison.Ordinal); // the service's answer, not the test plumbing
    }

    private sealed class FakeCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("test-token", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    /// <summary>Speaks just enough of the Key Vault REST API, including the bearer challenge.</summary>
    private sealed class FakeKeyVault(Dictionary<string, string> secrets) : HttpMessageHandler
    {
        public bool Forbidden { get; init; }

        public bool SawToken { get; private set; }

        public List<string> SecretsRead { get; } = [];

        public SecretClientOptions Options
        {
            get
            {
                var options = new SecretClientOptions { Transport = new HttpClientTransport(this) };
                options.Retry.MaxRetries = 0;
                return options;
            }
        }

        // The configuration provider loads synchronously.
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => Respond(request);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Respond(request));

        private HttpResponseMessage Respond(HttpRequestMessage request)
        {
            if (request.Headers.Authorization is null)
            {
                var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                challenge.Headers.TryAddWithoutValidation("WWW-Authenticate",
                    "Bearer authorization=\"https://login.microsoftonline.com/00000000-0000-0000-0000-000000000000\", resource=\"https://vault.azure.net\"");
                return challenge;
            }

            SawToken |= request.Headers.Authorization.Parameter == "test-token";
            if (Forbidden)
            {
                return Json(HttpStatusCode.Forbidden, new { error = new { code = "Forbidden", message = "Caller is not authorized." } });
            }

            var path = request.RequestUri!.AbsolutePath.TrimEnd('/');
            if (path == "/secrets")
            {
                return Json(HttpStatusCode.OK, new
                {
                    value = secrets.Keys.Select(name => new { id = VaultUri + "secrets/" + name, attributes = new { enabled = true } }),
                    nextLink = (string?)null,
                });
            }

            var name = path["/secrets/".Length..].Split('/')[0];
            SecretsRead.Add(name);
            return secrets.TryGetValue(name, out var value)
                ? Json(HttpStatusCode.OK, new { value, id = $"{VaultUri}secrets/{name}/0123456789abcdef", attributes = new { enabled = true } })
                : Json(HttpStatusCode.NotFound, new { error = new { code = "SecretNotFound", message = "Not found." } });
        }

        private static HttpResponseMessage Json(HttpStatusCode status, object body) => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
    }

    /// <summary>A local stand-in for AWS Systems Manager (the JSON 1.1 protocol), reached through ServiceURL.</summary>
    private sealed class FakeSsm : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private FakeSsm(WebApplication app, string url)
        {
            _app = app;
            AwsOptions = new AWSOptions
            {
                Region = RegionEndpoint.EUCentral1,
                Credentials = new BasicAWSCredentials("AKIDTEST", "test-secret"),
                DefaultClientConfig = { ServiceURL = url, MaxErrorRetry = 0 },
            };
        }

        public AWSOptions AwsOptions { get; }

        public static async Task<FakeSsm> StartAsync(Dictionary<string, string> parameters, bool forbidden = false)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            var app = builder.Build();
            app.MapPost("/", async (HttpContext http) =>
            {
                using var request = await JsonDocument.ParseAsync(http.Request.Body);
                http.Response.ContentType = "application/x-amz-json-1.1";
                if (forbidden)
                {
                    http.Response.StatusCode = 400;
                    http.Response.Headers["x-amzn-ErrorType"] = "AccessDeniedException";
                    await http.Response.WriteAsJsonAsync(new Dictionary<string, string>
                    {
                        ["__type"] = "AccessDeniedException", ["message"] = "User is not authorized to perform this action.",
                    });
                    return;
                }

                var target = http.Request.Headers["X-Amz-Target"].ToString();
                if (target.EndsWith(".GetParametersByPath", StringComparison.Ordinal))
                {
                    var path = request.RootElement.GetProperty("Path").GetString()!.TrimEnd('/') + "/";
                    await http.Response.WriteAsJsonAsync(new Dictionary<string, object>
                    {
                        ["Parameters"] = parameters.Where(p => p.Key.StartsWith(path, StringComparison.Ordinal)).Select(Parameter).ToList(),
                    });
                }
                else if (target.EndsWith(".GetParameter", StringComparison.Ordinal)
                    && parameters.SingleOrDefault(p => p.Key == request.RootElement.GetProperty("Name").GetString()) is { Key: not null } found)
                {
                    await http.Response.WriteAsJsonAsync(new Dictionary<string, object> { ["Parameter"] = Parameter(found) });
                }
                else
                {
                    http.Response.StatusCode = 400;
                    await http.Response.WriteAsJsonAsync(new Dictionary<string, string>
                    {
                        ["__type"] = "ParameterNotFound", ["message"] = target,
                    });
                }
            });

            await app.StartAsync();
            return new FakeSsm(app, app.Urls.Single());
        }

        private static Dictionary<string, object> Parameter(KeyValuePair<string, string> p) => new()
        {
            ["Name"] = p.Key, ["Type"] = "SecureString", ["Value"] = p.Value, ["Version"] = 1,
        };

        public async ValueTask DisposeAsync() => await _app.DisposeAsync();
    }
}
