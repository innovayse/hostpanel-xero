namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>The Xero addresses the plugin talks to. Tests point all three at a local stub server.</summary>
/// <param name="AuthorizeUrl">The OAuth 2.0 authorize address the administrator's browser opens.</param>
/// <param name="IdentityOrigin">The origin of the token endpoint (<c>/connect/token</c>).</param>
/// <param name="ApiOrigin">The origin of the connections endpoint and of the Accounting API.</param>
public sealed record XeroEndpoints(Uri AuthorizeUrl, Uri IdentityOrigin, Uri ApiOrigin)
{
    /// <summary>The production addresses, from the Xero OpenAPI definitions (<c>xero-identity.yaml</c>, <c>xero_accounting.yaml</c>).</summary>
    public static readonly XeroEndpoints Production = new(
        new Uri("https://login.xero.com/identity/connect/authorize"),
        new Uri("https://identity.xero.com/"),
        new Uri("https://api.xero.com/"));
}
