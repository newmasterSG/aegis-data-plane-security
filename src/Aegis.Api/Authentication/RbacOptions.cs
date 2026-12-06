using Aegis.Contracts.Security;
using Microsoft.Extensions.Options;

namespace Aegis.Api.Authentication;

/// <summary>
/// Role-based access control: identity-provider roles → Aegis permissions (<see cref="Permissions"/>).
/// Configured under <c>Aegis:Rbac:Roles</c>; roles not listed grant nothing.
/// </summary>
public sealed class RbacOptions
{
    public const string SectionName = "Aegis:Rbac";

    public Dictionary<string, string[]> Roles { get; set; } = new(StringComparer.Ordinal);

    public IReadOnlyList<string> PermissionsFor(IEnumerable<string> roles) =>
        roles
            .SelectMany(r => Roles.TryGetValue(r, out var permissions) ? permissions : [])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
}

/// <summary>Fails startup on a typo in the role map instead of silently granting nothing.</summary>
internal sealed class RbacOptionsValidator : IValidateOptions<RbacOptions>
{
    public ValidateOptionsResult Validate(string? name, RbacOptions options)
    {
        var unknown = options.Roles
            .SelectMany(r => r.Value.Where(p => !Permissions.All.Contains(p)).Select(p => $"{r.Key} → {p}"))
            .ToList();

        return unknown.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(
                $"Unknown permissions in Aegis:Rbac:Roles: {string.Join(", ", unknown)}. Valid: {string.Join(", ", Permissions.All)}.");
    }
}
