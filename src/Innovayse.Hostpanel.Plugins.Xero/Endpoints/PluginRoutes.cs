namespace Innovayse.Hostpanel.Plugins.Xero.Endpoints;

/// <summary>The route templates, exactly as <c>plugin.json</c> declares them.</summary>
public static class PluginRoutes
{
    /// <summary>The route value holding the panel invoice id.</summary>
    public const string InvoiceIdValue = "invoiceId";

    /// <summary>The route value holding the panel credit note id.</summary>
    public const string CreditNoteIdValue = "creditNoteId";

    /// <summary>Reads the connection (admin GET).</summary>
    public const string Connection = "/connection";

    /// <summary>Starts the OAuth flow and answers the authorize address (admin POST).</summary>
    public const string Authorize = "/connection/authorize";

    /// <summary>Forgets the stored connection (admin POST).</summary>
    public const string Disconnect = "/connection/disconnect";

    /// <summary>Reads the sync state of an invoice (admin GET).</summary>
    public const string InvoiceSync = "/invoices/{invoiceId}/sync";

    /// <summary>Reads the sync state of a credit note (admin GET).</summary>
    public const string CreditNoteSync = "/credit-notes/{creditNoteId}/sync";

    /// <summary>Reads the backfill checkpoint (admin GET).</summary>
    public const string Backfill = "/backfill";

    /// <summary>Processes the next page of the backfill (admin POST).</summary>
    public const string BackfillRun = "/backfill/run";

    /// <summary>Starts the backfill over from the first page (admin POST).</summary>
    public const string BackfillRestart = "/backfill/restart";

    /// <summary>The OAuth redirect URI Xero sends the browser back to (callback GET).</summary>
    public const string OAuthCallback = "/oauth/callback";

    /// <summary>The webhook delivery address (callback POST).</summary>
    public const string Webhook = "/webhooks";
}
