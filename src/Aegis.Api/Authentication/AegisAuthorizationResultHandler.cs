using Aegis.Contracts.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Aegis.Api.Authentication;

/// <summary>Records every authorization denial as a security event and answers in the OpenAI error format.</summary>
internal sealed class AegisAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Forbidden)
        {
            var required = policy.Requirements
                .OfType<ClaimsAuthorizationRequirement>()
                .Where(r => r.ClaimType == AegisClaims.Permission)
                .SelectMany(r => r.AllowedValues ?? [])
                .ToList();

            HttpSecurityEvents.Publish(context, SecurityEventTypes.AuthorizationDenied, SecuritySeverity.Medium,
                new() { ["required_permissions"] = required, ["roles"] = context.User.GetAll(AegisClaims.Role) });

            await AuthResponses.WriteForbiddenAsync(context, "insufficient_permissions",
                $"This operation requires permission: {string.Join(", ", required)}.");
            return;
        }

        await _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
