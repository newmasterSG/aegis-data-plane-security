using System.Security.Claims;
using System.Text.Encodings.Web;
using Aegis.Contracts.Gateway;
using Aegis.Contracts.Security;
using Aegis.Gateway.OpenAi;
using Aegis.Security.ApiKeys;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Aegis.Api.Authentication;

public static class ApiKeyDefaults
{
    public const string Scheme = "AegisApiKey";
    public const string Header = "x-api-key";
}

/// <summary>
/// Authenticates <c>Authorization: Bearer aeg_...</c> (what OpenAI SDKs send) or <c>x-api-key: aeg_...</c>.
/// The presented key is hashed and looked up by hash; the raw key is never logged or stored. The key's scopes are
/// its permissions (keys have no roles).
/// </summary>
public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IApiKeyStore apiKeys,
    TimeProvider timeProvider) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var key = ReadPresentedKey();
        if (key is null)
        {
            return AuthenticateResult.NoResult();
        }

        if (!ApiKeyCodec.LooksValid(key))
        {
            return Fail("malformed_key", null);
        }

        // Only the non-secret display prefix ever leaves this method.
        var prefix = key[..Math.Min(ApiKeyCodec.DisplayPrefixLength, key.Length)];

        var identity = await apiKeys.FindByHashAsync(ApiKeyCodec.Hash(key), Context.RequestAborted);
        if (identity is null)
        {
            return Fail("unknown_key", prefix);
        }

        if (identity.RevokedAt is not null)
        {
            return Fail("revoked_key", identity.ApiKeyId.ToString());
        }

        if (identity.ExpiresAt <= timeProvider.GetUtcNow())
        {
            return Fail("expired_key", identity.ApiKeyId.ToString());
        }

        if (!identity.TenantIsActive)
        {
            return Fail("tenant_inactive", identity.ApiKeyId.ToString());
        }

        var keyId = identity.ApiKeyId.ToString();
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, keyId),
            new(AegisClaims.PrincipalType, PrincipalTypes.ApiKey),
            new(AegisClaims.Subject, keyId),
            new(AegisClaims.Name, keyId),
            new(AegisClaims.ApiKeyId, keyId),
            new(AegisClaims.TenantId, identity.TenantId.ToString()),
            new(AegisClaims.Tenant, identity.TenantSlug),
        };
        claims.AddRange(identity.Scopes
            .Where(Permissions.All.Contains)
            .Select(s => new Claim(AegisClaims.Permission, s)));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, ApiKeyDefaults.Scheme, AegisClaims.Name, AegisClaims.Role));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, ApiKeyDefaults.Scheme));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        AuthResponses.WriteUnauthorizedAsync(Context);

    private AuthenticateResult Fail(string reason, string? subject)
    {
        HttpSecurityEvents.AuthenticationFailed(Context, ApiKeyDefaults.Scheme, reason, subject);
        return AuthenticateResult.Fail(reason);
    }

    private string? ReadPresentedKey()
    {
        var authorization = Request.Headers.Authorization.ToString();
        if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return authorization["Bearer ".Length..].Trim();
        }

        var header = Request.Headers[ApiKeyDefaults.Header].ToString();
        return string.IsNullOrWhiteSpace(header) ? null : header.Trim();
    }
}

internal static class AuthResponses
{
    public static Task WriteUnauthorizedAsync(HttpContext http)
    {
        if (http.Response.HasStarted)
        {
            return Task.CompletedTask;
        }

        http.Response.StatusCode = StatusCodes.Status401Unauthorized;
        http.Response.Headers.WWWAuthenticate = "Bearer";
        return http.Response.WriteAsJsonAsync(
            new ErrorEnvelopeDto(new ErrorDto(
                "Missing or invalid credentials. Send 'Authorization: Bearer <Aegis API key or Keycloak access token>'.",
                "invalid_request_error", "invalid_credentials")),
            GatewayJsonContext.Default.ErrorEnvelopeDto);
    }

    public static Task WriteForbiddenAsync(HttpContext http, string code, string message)
    {
        http.Response.StatusCode = StatusCodes.Status403Forbidden;
        return http.Response.WriteAsJsonAsync(
            new ErrorEnvelopeDto(new ErrorDto(message, "permission_error", code)),
            GatewayJsonContext.Default.ErrorEnvelopeDto);
    }
}
