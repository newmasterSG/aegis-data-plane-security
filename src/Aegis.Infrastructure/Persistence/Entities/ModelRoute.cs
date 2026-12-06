namespace Aegis.Infrastructure.Persistence.Entities;

/// <summary>
/// Maps the model name a client asks for (<see cref="Alias"/>) to a concrete provider and model. A route with no
/// <see cref="TenantId"/> is global; a tenant route with the same alias overrides it for that tenant.
/// </summary>
public sealed class ModelRoute
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <summary><c>null</c> for a global route.</summary>
    public Guid? TenantId { get; set; }

    public Tenant? Tenant { get; set; }

    /// <summary>What clients send as <c>model</c>, e.g. <c>chat-default</c>.</summary>
    public required string Alias { get; set; }

    /// <summary>Provider key, e.g. <c>ollama</c> or <c>vllm</c>.</summary>
    public required string Provider { get; set; }

    /// <summary>The model as the provider names it, e.g. <c>llama3.2:1b</c>.</summary>
    public required string ProviderModel { get; set; }

    public bool IsEnabled { get; set; } = true;

    /// <summary>Set by the database on insert.</summary>
    public DateTimeOffset CreatedAt { get; private set; }
}
