namespace Aegis.Infrastructure.Persistence.Entities;

/// <summary>This deployment's identity and license token. Always exactly one row (<see cref="SingletonId"/>).</summary>
public sealed class LicenseState
{
    public const short SingletonId = 1;

    public short Id { get; init; } = SingletonId;

    public Guid DeploymentId { get; init; }

    /// <summary>Signed token as received. Verified on every load, so editing it here only breaks it.</summary>
    public string? Token { get; set; }

    /// <summary>Holder of the single administrator seat in Aegis Community, e.g. <c>user:{sub}</c>.</summary>
    public string? Administrator { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
