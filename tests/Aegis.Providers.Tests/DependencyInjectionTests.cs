using Aegis.Contracts.Abstractions;
using Aegis.Contracts.Models.Chat;
using Aegis.Providers.Ollama;
using Aegis.Providers.Vllm;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Aegis.Providers.Tests;

public sealed class DependencyInjectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ServiceProvider BuildProvider(
        Dictionary<string, string?> settings,
        FakeHttpMessageHandler? ollamaHandler = null,
        FakeHttpMessageHandler? vllmHandler = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddAegisProviders(configuration);

        if (ollamaHandler is not null)
        {
            services.AddHttpClient<OllamaChatProvider>().ConfigurePrimaryHttpMessageHandler(() => ollamaHandler);
        }

        if (vllmHandler is not null)
        {
            services.AddHttpClient<VllmChatProvider>().ConfigurePrimaryHttpMessageHandler(() => vllmHandler);
        }

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    [Fact]
    public void Defaults_register_ollama_only()
    {
        using var sp = BuildProvider([]);
        var resolver = sp.GetRequiredService<IChatModelProviderResolver>();

        Assert.Equal([ProviderNames.Ollama], resolver.ProviderNames);
        Assert.IsType<OllamaChatProvider>(resolver.Resolve("ollama"));
        Assert.IsType<OllamaChatProvider>(resolver.Resolve("OLLAMA")); // names are case-insensitive
        Assert.False(resolver.TryResolve(ProviderNames.Vllm, out _));
        Assert.Throws<KeyNotFoundException>(() => resolver.Resolve(ProviderNames.Vllm));
    }

    [Fact]
    public void Each_enabled_provider_gets_a_health_check()
    {
        using var sp = BuildProvider(new() { ["Aegis:Providers:Vllm:Enabled"] = "true" });

        var registrations = sp.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;

        Assert.Equal(["ollama", "vllm"], registrations.Select(r => r.Name).Order());
        Assert.All(registrations, r => Assert.Equal(HealthStatus.Degraded, r.FailureStatus));
    }

    [Fact]
    public void Ollama_can_be_disabled()
    {
        using var sp = BuildProvider(new() { ["Aegis:Providers:Ollama:Enabled"] = "false" });

        Assert.Empty(sp.GetRequiredService<IChatModelProviderResolver>().ProviderNames);
    }

    [Fact]
    public async Task Vllm_uses_configured_base_path_and_bearer_api_key()
    {
        var handler = FakeHttpMessageHandler.Json("""
            {"id":"cmpl-1","model":"Qwen/Qwen2.5-1.5B-Instruct",
             "choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}]}
            """);

        using var sp = BuildProvider(
            new()
            {
                ["Aegis:Providers:Vllm:Enabled"] = "true",
                ["Aegis:Providers:Vllm:BaseUrl"] = "http://gpu-box:8000/llm", // no trailing slash on purpose
                ["Aegis:Providers:Vllm:ApiKey"] = "s3cret",
            },
            vllmHandler: handler);

        var provider = sp.GetRequiredService<IChatModelProviderResolver>().Resolve(ProviderNames.Vllm);
        var response = await provider.CompleteAsync(
            new ChatRequest { Model = "Qwen/Qwen2.5-1.5B-Instruct", Messages = [ChatMessage.User("ping")] }, Ct);

        Assert.Equal("ok", response.Message.Content);
        Assert.Equal("http://gpu-box:8000/llm/v1/chat/completions", handler.LastRequest.Uri.ToString());
        Assert.Equal("Bearer s3cret", handler.LastRequest.Authorization);
    }

    [Fact]
    public async Task Vllm_without_api_key_sends_no_authorization_and_lists_models()
    {
        var handler = FakeHttpMessageHandler.Json("""{"object":"list","data":[{"id":"Qwen/Qwen2.5-1.5B-Instruct","object":"model"}]}""");

        using var sp = BuildProvider(new() { ["Aegis:Providers:Vllm:Enabled"] = "true" }, vllmHandler: handler);

        var models = await sp.GetRequiredService<IChatModelProviderResolver>().Resolve("vllm").ListModelsAsync(Ct);

        Assert.Equal(["Qwen/Qwen2.5-1.5B-Instruct"], models);
        Assert.Equal("http://localhost:8000/v1/models", handler.LastRequest.Uri.ToString());
        Assert.Null(handler.LastRequest.Authorization);
    }

    [Fact]
    public void Invalid_options_fail_validation()
    {
        using var sp = BuildProvider(new()
        {
            ["Aegis:Providers:Ollama:BaseUrl"] = "not a url",
            ["Aegis:Providers:Ollama:RequestTimeout"] = "02:00:00",
        });

        var ex = Assert.Throws<OptionsValidationException>(() => sp.GetRequiredService<IOptions<OllamaOptions>>().Value);

        Assert.Contains(ex.Failures, f => f.Contains(nameof(OllamaOptions.BaseUrl)));
        Assert.Contains(ex.Failures, f => f.Contains(nameof(OllamaOptions.RequestTimeout)));
    }
}
