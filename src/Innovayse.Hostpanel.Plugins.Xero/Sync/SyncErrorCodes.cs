namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>The error codes stored as the last error of a document. None carries a secret.</summary>
public static class SyncErrorCodes
{
    /// <summary>Xero is not connected, or the refresh token was refused: connect again.</summary>
    public const string NotConnected = "notConnected";

    /// <summary>Xero could not be reached, timed out, limited the rate or failed; retried.</summary>
    public const string VendorUnavailable = "vendorUnavailable";

    /// <summary>Xero refused the document; the detail says why.</summary>
    public const string VendorRejected = "vendorRejected";

    /// <summary>The document currency has no line in the account map.</summary>
    public const string CurrencyNotMapped = "currencyNotMapped";

    /// <summary>The taxes on a line are not in the tax map; the detail names them. Nothing was posted.</summary>
    public const string TaxNotMapped = "taxNotMapped";

    /// <summary>A payment or refund is in another currency than its invoice; retrying cannot fix it.</summary>
    public const string CurrencyMismatch = "currencyMismatch";

    /// <summary>The credit note a refund was issued against has not reached Xero yet; retried.</summary>
    public const string CreditNotePending = "creditNotePending";

    /// <summary>A payment reversal names no payment and no single payment of its amount exists; the administrator must act in Xero.</summary>
    public const string ReversalUnmatched = "reversalUnmatched";

    /// <summary>A refund without a panel credit note cannot be split over the invoice lines.</summary>
    public const string RefundNotAllocatable = "refundNotAllocatable";

    /// <summary>Whether retrying cannot change the outcome, so the delivery is acknowledged and the record keeps the error.</summary>
    /// <param name="code">The error code, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> for an error only the administrator can clear.</returns>
    public static bool IsTerminal(string? code)
    {
        return code is CurrencyMismatch or ReversalUnmatched or RefundNotAllocatable;
    }
}
