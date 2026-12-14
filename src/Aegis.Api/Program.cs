using Aegis.Api.Authentication;
using Aegis.Api.Configuration;
using Aegis.Api.Development;
using Aegis.Api.Endpoints;
using Aegis.Api.Health;
using Aegis.Contracts.Licensing;
#if AEGIS_EE
using Aegis.Enterprise;
#endif
using Aegis.Gateway;
using Aegis.Infrastructure;
using Aegis.Infrastructure.Persistence;
using Aegis.Policy;
using Aegis.Providers;
using Aegis.Security;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// The customer's own vault (Azure Key Vault, AWS Parameter Store / Secrets Manager), before anything reads configuration.
builder.Configuration.AddAegisSecretSources();

var isSeedCommand = args.Contains(DevSeeder.Command);
var isResetAdministratorCommand = args.Contains("reset-administrator");
var isMigrateCommand = args.Contains("migrate");

builder.Services.AddOpenApi();
builder.Services.AddSingleton(TimeProvider.System);

// One JSON style across the API (matches the OpenAI wire format): snake_case, enums as lower-case strings.
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower;
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.SnakeCaseLower));
});

// Data plane: persistence, model providers, content inspection (Presidio + secrets), policy (OPA), pipeline.
builder.Services.AddAegisPersistence(builder.Configuration);
builder.Services.AddAegisProviders(builder.Configuration);
builder.Services.AddAegisSecurity(builder.Configuration);
builder.Services.AddAegisPolicy(builder.Configuration, enableSync: !isSeedCommand && !isResetAdministratorCommand && !isMigrateCommand);
builder.Services.AddAegisGateway(); // Aegis Community, unless the enterprise module replaces the edition

#if AEGIS_EE
// Enterprise module (ee/): the license decides the edition. Verified offline against the vendor's public keys,
// renewed from the license server.
builder.Services.AddAegisEnterprise(builder.Configuration, builder.Environment);
#endif

// Identity: API keys (services) + Keycloak/OIDC (people), RBAC permissions, security events on failures.
builder.Services.AddAegisAuth(builder.Configuration);

var app = builder.Build();

// Applies the schema and data migrations (policy upgrades included) without the .NET SDK, e.g. as a one-shot container
// before the gateway starts. The gateway never migrates on its own startup, so replicas rolling out together cannot
// race on the schema, and a running gateway never needs DDL rights.
if (isMigrateCommand)
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AegisDbContext>().Database.MigrateAsync();
    Console.WriteLine("The database schema is up to date.");
    return;
}

if (isSeedCommand)
{
    await DevSeeder.RunAsync(app.Services);
    return;
}

// Community has one administrator. This hands the role to whoever creates the next API key.
if (isResetAdministratorCommand)
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<ILicenseStore>().ResetAdministratorAsync();
    Console.WriteLine("The administrator seat is free.");
    return;
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// No HTTPS redirection: API clients drop the Authorization header when following a redirect to another origin,
// and by the time a redirect is sent the key has already crossed the wire. Terminate TLS at the edge proxy, or
// call the https:// URL directly.

app.UseAuthentication();
app.UseAuthorization();

app.MapAegisGateway();
app.MapAegisAdmin();
#if AEGIS_EE
app.MapAegisEnterprise();
#endif
app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = HealthResponseWriter.WriteAsync });

app.Run();
