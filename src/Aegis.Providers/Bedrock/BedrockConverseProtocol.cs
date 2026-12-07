using System.Net.Http.Headers;
using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Models.Chat;
using Amazon.Runtime;
using Amazon.Runtime.CredentialManagement;
using Amazon.Runtime.Credentials;
using Microsoft.Extensions.Logging;

namespace Aegis.Providers.Bedrock;

/// <summary>Supplies AWS credentials for each request. Must cache and refresh them itself.</summary>
public delegate ValueTask<AwsCredentials> AwsCredentialSource(CancellationToken cancellationToken);

/// <summary>
/// The Bedrock Converse API for the gateway: path, body, answer, and the credential. A Bedrock API key goes out as a
/// bearer token; otherwise every request is signed with SigV4 for the configured region.
/// </summary>
public sealed class BedrockConverseProtocol : IProviderProtocol
{
    /// <summary>The SigV4 signing name of both the runtime and the control plane.</summary>
    internal const string SigningService = "bedrock";

    private readonly string _region;
    private readonly string? _apiKey;
    private readonly AwsCredentialSource _credentials;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    public BedrockConverseProtocol(BedrockOptions options, AwsCredentialSource credentials, TimeProvider time, ILogger<BedrockConverseProtocol> logger)
    {
        _region = options.Region;
        _apiKey = string.IsNullOrWhiteSpace(options.ApiKey) ? null : options.ApiKey;
        _credentials = credentials;
        _time = time;
        _logger = logger;
    }

    /// <summary>True when requests carry a Bedrock API key rather than a SigV4 signature.</summary>
    public bool UsesApiKey => _apiKey is not null;

    public string GetChatPath(ChatRequest request) => BedrockConverseCodec.ConversePath(request.Model);

    public byte[] SerializeRequest(ChatRequest request) => BedrockConverseCodec.SerializeRequest(request);

    public ChatResponse DeserializeResponse(string provider, ReadOnlySpan<byte> body, string requestedModel) =>
        BedrockConverseCodec.DeserializeResponse(provider, body, requestedModel);

    public async ValueTask AuthenticateAsync(HttpRequestMessage request, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        if (_apiKey is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            return;
        }

        AwsCredentials credentials;
        try
        {
            credentials = await _credentials(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Logged here because on the gateway path the transport only reports that the request could not be built.
            _logger.LogError(ex, "No AWS credentials for Amazon Bedrock: {Reason}", ex.Message);
            throw;
        }

        AwsSigV4.Sign(request, body.Span, credentials, _region, SigningService, _time.GetUtcNow());
    }

    /// <summary>
    /// Credentials from the AWS SDK: the named <paramref name="profile"/>, or the default chain. Resolved on first use,
    /// not at startup, and retried on the next request if that fails. The SDK caches and refreshes them.
    /// </summary>
    public static AwsCredentialSource FromAwsSdk(string? profile)
    {
        AWSCredentials? source = null;
        return async cancellationToken =>
        {
            source ??= await ResolveAsync(profile).ConfigureAwait(false);
            var current = await source.GetCredentialsAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            return new AwsCredentials(current.AccessKey, current.SecretKey, current.UseToken ? current.Token : null);
        };
    }

    private static async Task<AWSCredentials> ResolveAsync(string? profile)
    {
        if (string.IsNullOrWhiteSpace(profile))
        {
            return await DefaultAWSCredentialsIdentityResolver.GetCredentialsAsync(null).ConfigureAwait(false);
        }

        return new CredentialProfileStoreChain().TryGetAWSCredentials(profile, out var credentials)
            ? credentials
            : throw new InvalidOperationException($"AWS profile '{profile}' was not found in the shared config or credentials file.");
    }
}
