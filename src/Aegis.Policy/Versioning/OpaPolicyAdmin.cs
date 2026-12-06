using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Aegis.Policy.PolicyEvaluator;
using Aegis.Policy.PolicyModels;
using Microsoft.Extensions.Options;

namespace Aegis.Policy.Versioning;

/// <summary>Outcome of publishing a module: OPA compiles it first and rejects it atomically on error.</summary>
public sealed record OpaPublishResult(bool Accepted, string? Error);

/// <summary>OPA Policy API client: reads and replaces the module that holds the gateway policy.</summary>
public sealed class OpaPolicyAdmin(HttpClient httpClient, IOptions<OpaOptions> options)
{
    /// <summary>Returns the module's Rego source as OPA holds it, or <c>null</c> if OPA has no such module.</summary>
    public async Task<string?> GetModuleAsync(CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(ModulePath, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync(OpaJsonContext.Default.OpaPolicyResponse, cancellationToken)
            .ConfigureAwait(false);
        return body?.Result?.Raw;
    }

    /// <summary>
    /// Creates or replaces the module. OPA compiles it together with everything else loaded; on a compile error
    /// (400) the previous module stays in force and the error text is returned.
    /// </summary>
    public async Task<OpaPublishResult> PutModuleAsync(string rego, CancellationToken cancellationToken = default)
    {
        using var content = new StringContent(rego, Encoding.UTF8, "text/plain");
        using var response = await httpClient.PutAsync(ModulePath, content, cancellationToken).ConfigureAwait(false);

        if (response.IsSuccessStatusCode)
        {
            return new OpaPublishResult(true, null);
        }

        var detail = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            return new OpaPublishResult(false, ExtractCompileErrors(detail));
        }

        throw new HttpRequestException($"OPA returned {(int)response.StatusCode}: {detail}", null, response.StatusCode);
    }

    private string ModulePath => $"v1/policies/{options.Value.ModuleId}";

    // {"code":"invalid_parameter","message":"error(s) occurred while compiling module(s)","errors":[{"message":"...","location":{"row":3}}]}
    private static string ExtractCompileErrors(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var messages = new List<string>();
            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
            {
                foreach (var error in errors.EnumerateArray())
                {
                    var message = error.TryGetProperty("message", out var m) ? m.GetString() : null;
                    var row = error.TryGetProperty("location", out var loc) && loc.TryGetProperty("row", out var r) ? r.GetInt32() : (int?)null;
                    messages.Add(row is null ? message ?? "unknown error" : $"line {row}: {message}");
                }
            }

            if (messages.Count > 0)
            {
                return string.Join("; ", messages);
            }

            if (root.TryGetProperty("message", out var top))
            {
                return top.GetString() ?? body;
            }
        }
        catch (JsonException)
        {
        }

        return body;
    }
}
