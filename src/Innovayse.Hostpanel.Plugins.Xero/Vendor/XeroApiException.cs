namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>
/// A failed Xero call. The message is fixed per fault and never holds a token, an address or a request body.
/// <see cref="VendorMessage"/> holds Xero's own validation text for a rejected document, shown to the administrator on the
/// invoice page and never logged.
/// </summary>
public sealed class XeroApiException : Exception
{
    /// <summary>Initializes the exception.</summary>
    /// <param name="fault">Why the call failed.</param>
    /// <param name="vendorMessage">Xero's validation text, or <see langword="null"/>.</param>
    /// <param name="retryAfter">How long Xero asks to wait after a rate limit, or <see langword="null"/>.</param>
    public XeroApiException(XeroFault fault, string? vendorMessage = null, TimeSpan? retryAfter = null)
        : base($"The Xero call failed ({fault}).")
    {
        Fault = fault;
        VendorMessage = vendorMessage;
        RetryAfter = retryAfter;
    }

    /// <summary>Gets how long Xero asks to wait after a rate limit, or <see langword="null"/>.</summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary>Gets why the call failed.</summary>
    public XeroFault Fault { get; }

    /// <summary>Gets Xero's validation text for a rejected document, or <see langword="null"/>.</summary>
    public string? VendorMessage { get; }

    /// <summary>Gets whether retrying the same request later can succeed.</summary>
    public bool IsTransient => Fault is not XeroFault.Rejected;
}
