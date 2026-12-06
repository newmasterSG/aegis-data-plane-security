using Aegis.Contracts.Security;
using Aegis.Gateway.ProviderRouter;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Aegis.Api.Authentication;

internal static class AuthenticationSetup
{
    public const string SelectorScheme = "Aegis";

    /// <summary>
    /// Two ways in, one model out: <c>aeg_</c> API keys for services and agents, Keycloak access tokens for people.
    /// A forwarding scheme picks per request; both produce the same <see cref="AegisClaims"/>. Every admin endpoint
    /// requires a permission (authorization policy named after it).
    /// </summary>
    public static IServiceCollection AddAegisAuth(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RbacOptions>().Bind(configuration.GetSection(RbacOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<RbacOptions>, RbacOptionsValidator>();
        services.AddOptions<OidcOptions>().Bind(configuration.GetSection(OidcOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddScoped<IGatewayCallerResolver, CallerResolver>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AegisAuthorizationResultHandler>();

        var oidcEnabled = configuration.GetSection(OidcOptions.SectionName).GetValue(nameof(OidcOptions.Enabled), true);

        var auth = services
            .AddAuthentication(SelectorScheme)
            .AddPolicyScheme(SelectorScheme, "API key or OIDC", o => o.ForwardDefaultSelector = ctx =>
            {
                var authorization = ctx.Request.Headers.Authorization.ToString();
                var isApiKey = ctx.Request.Headers.ContainsKey(ApiKeyDefaults.Header)
                    || authorization.StartsWith("Bearer aeg_", StringComparison.OrdinalIgnoreCase);
                return isApiKey || !oidcEnabled ? ApiKeyDefaults.Scheme : JwtBearerDefaults.AuthenticationScheme;
            })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyDefaults.Scheme, null);

        if (oidcEnabled)
        {
            auth.AddJwtBearer();
            services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
                .Configure<IOptions<OidcOptions>, IOptions<RbacOptions>>((jwt, oidcOptions, rbacOptions) =>
                {
                    var oidc = oidcOptions.Value;
                    jwt.Authority = oidc.Authority;
                    jwt.Audience = oidc.Audience;
                    jwt.RequireHttpsMetadata = oidc.RequireHttpsMetadata;
                    jwt.MapInboundClaims = false; // keep "sub", "groups", ... as issued
                    jwt.TokenValidationParameters.NameClaimType = AegisClaims.Name;
                    jwt.TokenValidationParameters.RoleClaimType = AegisClaims.Role;
                    jwt.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);
                    jwt.Events = new JwtBearerEvents
                    {
                        OnTokenValidated = ctx =>
                        {
                            OidcClaimsMapper.Map(ctx, oidc, rbacOptions.Value);
                            return Task.CompletedTask;
                        },
                        OnAuthenticationFailed = ctx =>
                        {
                            HttpSecurityEvents.AuthenticationFailed(ctx.HttpContext, JwtBearerDefaults.AuthenticationScheme,
                                ctx.Exception.GetType().Name);
                            return Task.CompletedTask;
                        },
                        OnChallenge = async ctx =>
                        {
                            ctx.HandleResponse(); // same OpenAI-style 401 body as the API-key scheme
                            await AuthResponses.WriteUnauthorizedAsync(ctx.HttpContext);
                        },
                    };
                });
        }

        services.AddAuthorization(options =>
        {
            foreach (var permission in Permissions.All)
            {
                options.AddPolicy(permission, p => p.RequireAuthenticatedUser().RequireClaim(AegisClaims.Permission, permission));
            }
        });

        return services;
    }
}
