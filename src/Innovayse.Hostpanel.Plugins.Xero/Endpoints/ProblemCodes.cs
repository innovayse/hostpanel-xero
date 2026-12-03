namespace Innovayse.Hostpanel.Plugins.Xero.Endpoints;

/// <summary>The problem codes the routes answer.</summary>
public static class ProblemCodes
{
    /// <summary>The route is not one of this plugin's.</summary>
    public const string RouteNotFound = "XERO_ROUTE_NOT_FOUND";

    /// <summary>The invoice id is not a positive whole number.</summary>
    public const string InvoiceIdInvalid = "XERO_INVOICE_ID_INVALID";

    /// <summary>The plugin holds no sync record for the invoice.</summary>
    public const string InvoiceNotFound = "XERO_INVOICE_NOT_FOUND";

    /// <summary>The credit note id is not a positive whole number.</summary>
    public const string CreditNoteIdInvalid = "XERO_CREDIT_NOTE_ID_INVALID";

    /// <summary>The plugin holds no sync record for the credit note.</summary>
    public const string CreditNoteNotFound = "XERO_CREDIT_NOTE_NOT_FOUND";

    /// <summary>The webhook signature is missing or wrong.</summary>
    public const string SignatureInvalid = "XERO_SIGNATURE_INVALID";

    /// <summary>The host does not offer the billing documents API, so a backfill cannot read documents.</summary>
    public const string BackfillUnavailable = "XERO_BACKFILL_UNAVAILABLE";

    /// <summary>The host refused to let this plugin read billing documents.</summary>
    public const string BackfillNotAllowed = "XERO_BACKFILL_NOT_ALLOWED";

    /// <summary>Another backfill call is being processed right now.</summary>
    public const string BackfillBusy = "XERO_BACKFILL_BUSY";

    /// <summary>The <c>since</c> value is not an ISO 8601 date and time.</summary>
    public const string SinceInvalid = "XERO_SINCE_INVALID";
}
