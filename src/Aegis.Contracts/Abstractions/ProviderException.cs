using System.Net;

namespace Aegis.Contracts.Abstractions;

/// <summary>A model provider failed to serve a request.</summary>
public sealed class ProviderException : Exception
{
    public ProviderException(
        string providerName,
        string message,
        HttpStatusCode? statusCode = null,
        bool isTransient = false,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ProviderName = providerName;
        StatusCode = statusCode;
        IsTransient = isTransient;
    }

    public string ProviderName { get; }

    /// <summary>Upstream HTTP status, or <c>null</c> if the request never got a response.</summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>True when retrying later (or on another backend) may succeed: timeouts, 429, 5xx, connection errors.</summary>
    public bool IsTransient { get; }
}
