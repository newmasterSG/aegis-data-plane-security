namespace Aegis.Contracts.Security;

/// <summary>
/// A guardrail dependency (Presidio, OPA, ...) could not produce a verdict. The gateway treats this as
/// <b>fail closed</b>: nothing is sent to (or returned from) a model without a verdict.
/// </summary>
public sealed class GuardrailUnavailableException(string component, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>Which guardrail failed, e.g. <c>presidio</c> or <c>opa</c>.</summary>
    public string Component { get; } = component;
}
