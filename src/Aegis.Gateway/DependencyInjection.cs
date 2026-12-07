using Aegis.Contracts.Editions;
using Aegis.Gateway.ProviderRouter;
using Aegis.Gateway.RequestPipeline;
using Aegis.Gateway.Streaming;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Yarp.ReverseProxy.Configuration;

namespace Aegis.Gateway;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the chat completion pipeline and the YARP proxy that forwards to model providers. Requires the
    /// providers, security, policy and persistence registrations (<c>AddAegisProviders</c>, <c>AddAegisSecurity</c>,
    /// <c>AddAegisPolicy</c>, <c>AddAegisPersistence</c>) and an <see cref="IGatewayCallerResolver"/>.
    /// </summary>
    /// <remarks>
    /// Also registers the edition in force: <see cref="CommunityEdition"/>, unless an <see cref="IEdition"/> is already
    /// registered or is replaced later (the enterprise module does that).
    /// </remarks>
    public static IServiceCollection AddAegisGateway(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<CommunityEdition>();
        services.TryAddScoped<IEdition>(sp => sp.GetRequiredService<CommunityEdition>());
        services.AddScoped<ChatCompletionPipeline>();

        services.AddOptions<StreamKeepAliveOptions>()
            .BindConfiguration(StreamKeepAliveOptions.SectionName)
            .Validate(o => o.Delay >= TimeSpan.Zero && o.Interval > TimeSpan.Zero,
                $"{StreamKeepAliveOptions.SectionName}: Delay must not be negative and Interval must be positive.")
            .ValidateOnStart();

        services.AddSingleton<ProviderClusters>();
        services.AddSingleton<IProxyConfigProvider>(sp => sp.GetRequiredService<ProviderClusters>().ToProxyConfig());
        services.AddReverseProxy()
            .AddTransforms(ForwardTransforms.Configure)
            // Trace propagation copies the caller's "baggage" and "tracestate" headers onto outgoing requests. They
            // are free text nobody inspects, so they must not reach a provider.
            .ConfigureHttpClient((_, handler) => handler.ActivityHeadersPropagator = null);

        return services;
    }

    /// <summary>
    /// Maps <c>POST /v1/chat/completions</c>. Order matters: the guard runs first and decides whether the proxy steps
    /// after it run at all.
    /// </summary>
    public static IEndpointRouteBuilder MapAegisGateway(this IEndpointRouteBuilder app)
    {
        app.MapReverseProxy(proxy =>
        {
            proxy.UseMiddleware<ChatCompletionsMiddleware>();
            proxy.UseLoadBalancing();
        });
        return app;
    }
}
