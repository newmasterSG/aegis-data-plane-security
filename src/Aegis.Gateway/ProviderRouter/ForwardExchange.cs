using Aegis.Contracts.Abstractions;

namespace Aegis.Gateway.ProviderRouter;

/// <summary>
/// One vetted request on its way through YARP, and what came back. Stored in <c>HttpContext.Features</c>; without it
/// the transforms refuse to send anything.
/// </summary>
internal sealed class ForwardExchange(ProviderEndpoint endpoint, IProviderProtocol protocol, string path, byte[] requestBody)
{
    public ProviderEndpoint Endpoint { get; } = endpoint;

    /// <summary>How the request is addressed and authenticated.</summary>
    public IProviderProtocol Protocol { get; } = protocol;

    /// <summary>Relative to the provider's base address, already escaped.</summary>
    public string Path { get; } = path;

    public byte[] RequestBody { get; } = requestBody;

    /// <summary>Provider status, or <c>null</c> if it never answered.</summary>
    public int? StatusCode { get; set; }

    /// <summary>The answer, held back for inspection. Only read for successful responses.</summary>
    public byte[]? ResponseBody { get; set; }

    /// <summary>Why the answer could not be read.</summary>
    public Exception? ReadError { get; set; }
}
