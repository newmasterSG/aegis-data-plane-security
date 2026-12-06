using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Models.Chat;
using Microsoft.Extensions.Logging;

namespace Aegis.Providers.OpenAiCompatible;

/// <summary>
/// Shared client for servers that implement the OpenAI Chat Completions API (<c>POST v1/chat/completions</c>),
/// which both Ollama and vLLM do. Subclasses add model listing, liveness and any auth.
/// The injected <see cref="HttpClient"/> must already have <see cref="HttpClient.BaseAddress"/> set.
/// </summary>
public abstract class OpenAiCompatibleChatProvider : IChatModelProvider
{
    private const int MaxErrorDetailChars = 2048;

    private static readonly HashSet<HttpStatusCode> TransientStatusCodes =
    [
        HttpStatusCode.RequestTimeout,
        HttpStatusCode.TooManyRequests,
        HttpStatusCode.InternalServerError,
        HttpStatusCode.BadGateway,
        HttpStatusCode.ServiceUnavailable,
        HttpStatusCode.GatewayTimeout,
    ];

    protected OpenAiCompatibleChatProvider(HttpClient httpClient, ILogger logger)
    {
        HttpClient = httpClient;
        Logger = logger;
    }

    public abstract string Name { get; }

    protected HttpClient HttpClient { get; }

    protected ILogger Logger { get; }

    public abstract Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default);

    public abstract Task<bool> PingAsync(CancellationToken cancellationToken = default);

    public async Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var httpRequest = CreateChatRequest(request, stream: false);
        using var response = await SendAsync(httpRequest, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);

        var body = await ReadJsonAsync(response, OpenAiJsonContext.Default.OpenAiChatCompletionResponse, cancellationToken)
            .ConfigureAwait(false);

        return OpenAiChatCodec.FromWire(Name, body, request.Model);
    }

    public async IAsyncEnumerable<ChatStreamChunk> StreamAsync(
        ChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var httpRequest = CreateChatRequest(request, stream: true);
        using var response = await SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var streamScope = stream.ConfigureAwait(false);
        using var reader = new StreamReader(stream);

        while (await ReadLineAsync(reader, cancellationToken).ConfigureAwait(false) is { } line)
        {
            // SSE: blank lines separate events, ':' lines are comments/keep-alives; only data fields matter here.
            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var data = line.AsMemory(5).Trim();
            if (data.Span.SequenceEqual("[DONE]"))
            {
                yield break;
            }

            var chunk = ParseChunk(data.Span);
            if (chunk is not null)
            {
                yield return chunk;
            }
        }

        throw new ProviderException(Name, "Stream ended before the [DONE] marker; the response may be truncated.",
            response.StatusCode, isTransient: true);
    }

    /// <summary>Hook for per-request headers (e.g. auth). Called for every request this provider sends.</summary>
    protected virtual void PrepareRequest(HttpRequestMessage request)
    {
    }

    /// <summary>GETs a JSON document from the provider, mapping failures to <see cref="ProviderException"/>.</summary>
    protected async Task<T> GetJsonAsync<T>(string path, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);
        return await ReadJsonAsync(response, typeInfo, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>True when <paramref name="path"/> answers 2xx; false on any failure except caller cancellation.</summary>
    protected async Task<bool> ProbeAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            PrepareRequest(request);
            using var response = await HttpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (
            (ex is HttpRequestException || ex is TaskCanceledException) && !cancellationToken.IsCancellationRequested)
        {
            Logger.LogDebug(ex, "Ping to provider {Provider} at {Path} failed", Name, path);
            return false;
        }
    }

    private static HttpRequestMessage CreateChatRequest(ChatRequest request, bool stream)
    {
        var wire = OpenAiChatCodec.ToWire(request, stream);

        return new HttpRequestMessage(HttpMethod.Post, OpenAiChatCodec.ChatCompletionsPath)
        {
            Content = JsonContent.Create(wire, OpenAiJsonContext.Default.OpenAiChatCompletionRequest),
        };
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken)
    {
        PrepareRequest(request);

        HttpResponseMessage response;
        try
        {
            response = await HttpClient.SendAsync(request, completionOption, cancellationToken).ConfigureAwait(false);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProviderException(Name, $"Request to {Name} timed out after {HttpClient.Timeout}.",
                isTransient: true, innerException: ex);
        }
        catch (HttpRequestException ex)
        {
            throw new ProviderException(Name, $"Could not reach {Name}: {ex.Message}",
                ex.StatusCode, isTransient: true, innerException: ex);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            var detail = await ReadErrorDetailAsync(response, cancellationToken).ConfigureAwait(false);
            Logger.LogWarning("Provider {Provider} returned {StatusCode} for {Method} {Path}: {Detail}",
                Name, (int)response.StatusCode, request.Method, request.RequestUri, detail);

            throw new ProviderException(Name, $"{Name} returned {(int)response.StatusCode} {response.ReasonPhrase}: {detail}",
                response.StatusCode, TransientStatusCodes.Contains(response.StatusCode));
        }
    }

    private async Task<T> ReadJsonAsync<T>(HttpResponseMessage response, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync(typeInfo, cancellationToken).ConfigureAwait(false)
                ?? throw new ProviderException(Name, "Provider returned an empty JSON body.", response.StatusCode);
        }
        catch (JsonException ex)
        {
            throw new ProviderException(Name, $"Provider returned malformed JSON: {ex.Message}", response.StatusCode,
                innerException: ex);
        }
    }

    private async Task<string?> ReadLineAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        try
        {
            return await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (
            (ex is IOException || ex is HttpRequestException) && !cancellationToken.IsCancellationRequested)
        {
            throw new ProviderException(Name, $"Connection to {Name} dropped mid-stream: {ex.Message}",
                isTransient: true, innerException: ex);
        }
    }

    private ChatStreamChunk? ParseChunk(ReadOnlySpan<char> data)
    {
        OpenAiChatCompletionChunk? chunk;
        try
        {
            chunk = JsonSerializer.Deserialize(data, OpenAiJsonContext.Default.OpenAiChatCompletionChunk);
        }
        catch (JsonException ex)
        {
            throw new ProviderException(Name, $"Provider sent a malformed stream event: {ex.Message}", innerException: ex);
        }

        if (chunk is null)
        {
            return null;
        }

        if (chunk.Error is { } error)
        {
            throw new ProviderException(Name,
                $"{Name} reported an error mid-stream: {error.Message ?? error.Type ?? "unknown error"}");
        }

        var choice = chunk.Choices?.FirstOrDefault();
        var content = choice?.Delta?.Content ?? string.Empty;
        var usage = OpenAiChatCodec.MapUsage(chunk.Usage);

        // Role-only openers and empty deltas carry nothing a consumer can use.
        if (content.Length == 0 && choice?.FinishReason is null && usage is null)
        {
            return null;
        }

        return new ChatStreamChunk(chunk.Id ?? string.Empty, chunk.Model ?? string.Empty, content, choice?.FinishReason, usage);
    }

    private static async Task<string> ReadErrorDetailAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string body;
        try
        {
            body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is IOException)
        {
            return "(error body unreadable)";
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            return "(empty body)";
        }

        // Shapes seen in practice: {"error":{"message":".."}} (OpenAI, Ollama /v1), {"error":".."} (Ollama native),
        // {"object":"error","message":".."} (older vLLM).
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("error", out var err))
                {
                    if (err.ValueKind == JsonValueKind.String)
                    {
                        return Truncate(err.GetString()!);
                    }

                    if (err.ValueKind == JsonValueKind.Object
                        && err.TryGetProperty("message", out var nested)
                        && nested.ValueKind == JsonValueKind.String)
                    {
                        return Truncate(nested.GetString()!);
                    }
                }

                if (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
                {
                    return Truncate(message.GetString()!);
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON; fall through to the raw text.
        }

        return Truncate(body);
    }

    private static string Truncate(string value) =>
        value.Length <= MaxErrorDetailChars ? value : string.Concat(value.AsSpan(0, MaxErrorDetailChars), "...");
}
