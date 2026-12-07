using Aegis.Contracts.Abstractions;
using Aegis.Providers.Bedrock;
using Aegis.Providers.Ollama;
using Aegis.Providers.Vllm;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Providers;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the model providers enabled in configuration (<c>Aegis:Providers:*</c>: Ollama, vLLM, Bedrock):
    /// <see cref="IChatModelProviderResolver"/> for health and model listing, and one <see cref="ProviderEndpoint"/>
    /// each for the gateway to forward chat completions to.
    /// </summary>
    /// <remarks>
    /// No retry/resilience handler on purpose: chat completions are not idempotent (a retried generation costs a
    /// second full inference), and fallback is a routing decision for the gateway, not the transport.
    /// </remarks>
    public static IServiceCollection AddAegisProviders(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IChatModelProviderResolver, ChatModelProviderResolver>();

        if (IsEnabled(configuration, OllamaOptions.SectionName, defaultValue: true))
        {
            services.AddOptions<OllamaOptions>()
                .Bind(configuration.GetSection(OllamaOptions.SectionName))
                .ValidateDataAnnotations()
                .ValidateOnStart();

            services.AddHttpClient<OllamaChatProvider>((sp, client) =>
            {
                var options = sp.GetRequiredService<IOptions<OllamaOptions>>().Value;
                client.BaseAddress = ToBaseAddress(options.BaseUrl);
                client.Timeout = options.RequestTimeout;
            });

            AddProvider<OllamaChatProvider>(services, ProviderNames.Ollama);
            services.AddSingleton(sp =>
            {
                var options = sp.GetRequiredService<IOptions<OllamaOptions>>().Value;
                return new ProviderEndpoint
                {
                    Name = ProviderNames.Ollama,
                    BaseAddress = ToBaseAddress(options.BaseUrl),
                    RequestTimeout = options.RequestTimeout,
                };
            });
        }

        if (IsEnabled(configuration, VllmOptions.SectionName, defaultValue: false))
        {
            services.AddOptions<VllmOptions>()
                .Bind(configuration.GetSection(VllmOptions.SectionName))
                .ValidateDataAnnotations()
                .ValidateOnStart();

            services.AddHttpClient<VllmChatProvider>((sp, client) =>
            {
                var options = sp.GetRequiredService<IOptions<VllmOptions>>().Value;
                client.BaseAddress = ToBaseAddress(options.BaseUrl);
                client.Timeout = options.RequestTimeout;
            });

            AddProvider<VllmChatProvider>(services, ProviderNames.Vllm);
            services.AddSingleton(sp =>
            {
                var options = sp.GetRequiredService<IOptions<VllmOptions>>().Value;
                return new ProviderEndpoint
                {
                    Name = ProviderNames.Vllm,
                    BaseAddress = ToBaseAddress(options.BaseUrl),
                    RequestTimeout = options.RequestTimeout,
                    BearerToken = string.IsNullOrWhiteSpace(options.ApiKey) ? null : options.ApiKey,
                };
            });
        }

        if (IsEnabled(configuration, BedrockOptions.SectionName, defaultValue: false))
        {
            services.AddOptions<BedrockOptions>()
                .Bind(configuration.GetSection(BedrockOptions.SectionName))
                .ValidateDataAnnotations()
                .Validate(o => string.IsNullOrWhiteSpace(o.ApiKey) || string.IsNullOrWhiteSpace(o.Profile),
                    $"{BedrockOptions.SectionName}: set ApiKey or Profile, not both.")
                .ValidateOnStart();

            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton(sp =>
                BedrockConverseProtocol.FromAwsSdk(sp.GetRequiredService<IOptions<BedrockOptions>>().Value.Profile));
            services.AddSingleton(sp => new BedrockConverseProtocol(
                sp.GetRequiredService<IOptions<BedrockOptions>>().Value,
                sp.GetRequiredService<AwsCredentialSource>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ILogger<BedrockConverseProtocol>>()));

            services.AddHttpClient<BedrockChatProvider>((sp, client) =>
            {
                client.Timeout = sp.GetRequiredService<IOptions<BedrockOptions>>().Value.RequestTimeout;
                client.MaxResponseContentBufferSize = BedrockChatProvider.MaxResponseBytes;
            });

            AddProvider<BedrockChatProvider>(services, ProviderNames.Bedrock);
            services.AddSingleton(sp =>
            {
                var options = sp.GetRequiredService<IOptions<BedrockOptions>>().Value;
                return new ProviderEndpoint
                {
                    Name = ProviderNames.Bedrock,
                    BaseAddress = options.RuntimeAddress,
                    RequestTimeout = options.RequestTimeout,
                    Protocol = sp.GetRequiredService<BedrockConverseProtocol>(),
                };
            });
        }

        return services;
    }

    private static bool IsEnabled(IConfiguration configuration, string sectionName, bool defaultValue) =>
        configuration.GetSection(sectionName).GetValue("Enabled", defaultValue);

    private static void AddProvider<TProvider>(IServiceCollection services, string name)
        where TProvider : class, IChatModelProvider
    {
        services.AddKeyedTransient<IChatModelProvider>(name, (sp, _) => sp.GetRequiredService<TProvider>());
        services.AddSingleton(new ProviderRegistration(name));

        services.AddHealthChecks().Add(new HealthCheckRegistration(
            name,
            sp => new ModelProviderHealthCheck(sp.GetRequiredKeyedService<IChatModelProvider>(name)),
            failureStatus: HealthStatus.Degraded,
            tags: ["provider"],
            timeout: TimeSpan.FromSeconds(5)));
    }

    // Relative request paths ("v1/chat/completions") only append to the base path when it ends with '/'.
    private static Uri ToBaseAddress(string baseUrl) =>
        new(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/", UriKind.Absolute);
}
