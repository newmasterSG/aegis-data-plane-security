namespace Aegis.Infrastructure.Persistence.Entities;

/// <summary>An organization (or isolated business unit) whose AI traffic Aegis governs.</summary>
public sealed class Tenant
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <summary>URL-safe unique handle, lowercase letters, digits and dashes (e.g. <c>acme-finance</c>).</summary>
    public required string Slug { get; set; }

    public required string Name { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Set by the database on insert.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    public ICollection<ApiKey> ApiKeys { get; } = [];

    public ICollection<ModelRoute> ModelRoutes { get; } = [];
}
