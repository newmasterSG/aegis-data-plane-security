namespace Aegis.Infrastructure.Persistence.Entities;

/// <summary>
/// A credential that a client (app, service or agent) presents to the gateway. Only a SHA-256 hash of the secret is
/// stored; the raw key is shown once at creation and cannot be recovered from the database.
/// </summary>
public sealed class ApiKey
{
    public const int KeyHashLength = 32;

    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; set; }

    public Tenant? Tenant { get; set; }

    /// <summary>Human label, e.g. "support-bot prod".</summary>
    public required string Name { get; set; }

    /// <summary>Non-secret leading characters of the key (e.g. <c>aeg_3f9a</c>), for lookup and display.</summary>
    public required string KeyPrefix { get; set; }

    /// <summary>SHA-256 of the full key; exactly <see cref="KeyHashLength"/> bytes.</summary>
    public required byte[] KeyHash { get; set; }

    public List<string> Scopes { get; set; } = [];

    /// <summary>Set by the database on insert.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }
}
