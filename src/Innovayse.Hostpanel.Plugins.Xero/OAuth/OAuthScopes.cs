namespace Innovayse.Hostpanel.Plugins.Xero.OAuth;

/// <summary>The OAuth scopes the plugin asks for: the least that writes contacts, invoices, payments and credit notes.</summary>
public static class OAuthScopes
{
    /// <summary>
    /// <c>offline_access</c> for a refresh token, <c>accounting.contacts</c> for contacts and <c>accounting.transactions</c>
    /// for invoices, credit notes and payments, as the Accounting OpenAPI definition lists them per operation.
    /// </summary>
    public const string Requested = "offline_access accounting.contacts accounting.transactions";
}
