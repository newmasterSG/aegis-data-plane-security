using System.Security.Claims;
using Aegis.Contracts.Gateway;

namespace Aegis.Gateway.ProviderRouter;

/// <summary>Turns the authenticated principal into a <see cref="GatewayCaller"/>. Implemented by the host.</summary>
public interface IGatewayCallerResolver
{
    Task<(GatewayCaller? Caller, string? Error)> ResolveAsync(ClaimsPrincipal user, CancellationToken cancellationToken);
}
