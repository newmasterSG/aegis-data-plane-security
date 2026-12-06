using Aegis.Infrastructure.Persistence;
using Aegis.Infrastructure.Persistence.Entities;
using Aegis.Security.ApiKeys;
using Microsoft.EntityFrameworkCore;

namespace Aegis.Api.Development;

/// <summary>
/// <c>dotnet run --project src/Aegis.Api -- seed-dev</c>: ensures a <c>dev</c> tenant and a global
/// <c>chat-default</c> route (Ollama, llama3.2:1b), then mints a new API key and prints it once.
/// </summary>
internal static class DevSeeder
{
    public const string Command = "seed-dev";

    public static async Task RunAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AegisDbContext>();

        var tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Slug == "dev", cancellationToken);
        if (tenant is null)
        {
            tenant = new Tenant { Slug = "dev", Name = "Development" };
            db.Tenants.Add(tenant);
        }

        if (!await db.ModelRoutes.AnyAsync(r => r.TenantId == null && r.Alias == "chat-default", cancellationToken))
        {
            db.ModelRoutes.Add(new ModelRoute { Alias = "chat-default", Provider = "ollama", ProviderModel = "llama3.2:1b" });
        }

        var key = ApiKeyCodec.Generate();
        db.ApiKeys.Add(new ApiKey
        {
            TenantId = tenant.Id,
            Name = $"dev {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm}",
            KeyPrefix = key.KeyPrefix,
            KeyHash = key.KeyHash,
            Scopes = ["chat:invoke"],
        });

        await db.SaveChangesAsync(cancellationToken);

        Console.WriteLine();
        Console.WriteLine("Tenant: dev    Model alias: chat-default -> ollama/llama3.2:1b");
        Console.WriteLine("API key (shown once, store it now):");
        Console.WriteLine($"  {key.Key}");
        Console.WriteLine();
    }
}
