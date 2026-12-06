using Aegis.Contracts.Security;
using Aegis.Licensing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Aegis.Enterprise.Endpoints;

/// <summary>Viewing and installing the license (<c>license:manage</c>).</summary>
internal static class LicenseEndpoints
{
    public sealed record InstallLicenseRequest(string? Token);

    public static IEndpointRouteBuilder MapLicenseEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/v1/admin");

        admin.MapGet("/license", (ILicenseProvider licenses) => Results.Ok(Describe(licenses.Current)))
            .RequireAuthorization(Permissions.LicenseManage);

        admin.MapPut("/license", async (InstallLicenseRequest body, HttpContext http, LicenseSynchronizer synchronizer, ILicenseProvider licenses, CancellationToken ct) =>
        {
            var error = await synchronizer.InstallAsync(body.Token ?? string.Empty, http.User.Actor(), ct);
            return error is null ? Results.Ok(Describe(licenses.Current)) : Problem(422, "license_rejected", error);
        }).RequireAuthorization(Permissions.LicenseManage);

        return app;
    }

    private static object Describe(LicenseSnapshot license) => new
    {
        status = license.Status, // deployment_id is what the vendor needs to issue an offline license
        deployment_id = license.DeploymentId,
        license_id = license.Claims?.LicenseId,
        customer = license.Claims?.Customer,
        edition = license.Edition,
        plan = license.Claims?.Plan,
        features = license.Claims?.Features ?? [],
        expires_at = license.Claims?.ExpiresAt,
        grace_until = license.Claims?.GraceUntil,
        error = license.Error,
    };

    // Same error shape as the core admin API.
    private static IResult Problem(int status, string code, string message) =>
        Results.Json(new { error = new { message, type = "invalid_request_error", code } }, statusCode: status);
}
