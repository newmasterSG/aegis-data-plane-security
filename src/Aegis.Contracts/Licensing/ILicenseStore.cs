namespace Aegis.Contracts.Licensing;

/// <param name="DeploymentId">Identifies this Aegis installation: one per database, shared by all replicas.</param>
/// <param name="Token">The installed license token as received. Untrusted until verified.</param>
public sealed record StoredLicense(Guid DeploymentId, string? Token);

/// <summary>Persists this deployment's identity and its license token.</summary>
public interface ILicenseStore
{
    /// <summary>Reads the license state, creating the deployment id on first use.</summary>
    Task<StoredLicense> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>Replaces the token; <c>null</c> removes it.</summary>
    Task SaveTokenAsync(string? token, CancellationToken cancellationToken = default);

    /// <summary>Takes the single Community administrator seat if it is free. Returns who holds it.</summary>
    Task<string> ClaimAdministratorAsync(string administrator, CancellationToken cancellationToken = default);

    /// <summary>Frees the seat, for handing over the role.</summary>
    Task ResetAdministratorAsync(CancellationToken cancellationToken = default);
}
