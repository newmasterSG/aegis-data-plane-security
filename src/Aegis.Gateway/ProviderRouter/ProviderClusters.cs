using System.Diagnostics.CodeAnalysis;
using Aegis.Contracts.Abstractions;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Forwarder;

namespace Aegis.Gateway.ProviderRouter;

/// <summary>
/// The YARP view of the enabled providers: one cluster per <see cref="ProviderEndpoint"/> and a single public route.
/// </summary>
/// <remarks>
/// The route points at <see cref="UnroutedCluster"/>, which has no destinations. A request only gets a real
/// destination when <see cref="YarpModelForwarder"/> reassigns it, which happens after the security checks. If the
/// guard were ever missing from the proxy pipeline, YARP would have nowhere to send the request.
/// </remarks>
internal sealed class ProviderClusters(IEnumerable<ProviderEndpoint> endpoints)
{
    public const string ChatPath = "/v1/chat/completions";
    public const string UnroutedCluster = "aegis-unrouted";

    private readonly Dictionary<string, ProviderEndpoint> _endpoints =
        endpoints.ToDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Only enabled providers; never <see cref="UnroutedCluster"/>, whatever a model route says.</summary>
    public bool TryGet(string provider, [NotNullWhen(true)] out ProviderEndpoint? endpoint) =>
        _endpoints.TryGetValue(provider, out endpoint);

    public InMemoryConfigProvider ToProxyConfig()
    {
        var route = new RouteConfig
        {
            RouteId = "chat-completions",
            ClusterId = UnroutedCluster,
            Match = new RouteMatch { Path = ChatPath, Methods = ["POST"] },
            AuthorizationPolicy = "default", // any authenticated caller; OPA decides the rest
        };

        var clusters = _endpoints.Values
            .Select(e => new ClusterConfig
            {
                ClusterId = e.Name,
                Destinations = new Dictionary<string, DestinationConfig>
                {
                    ["primary"] = new() { Address = e.BaseAddress.AbsoluteUri },
                },
                HttpRequest = new ForwarderRequestConfig { ActivityTimeout = e.RequestTimeout },
            })
            .Prepend(new ClusterConfig { ClusterId = UnroutedCluster })
            .ToList();

        return new InMemoryConfigProvider([route], clusters);
    }
}
