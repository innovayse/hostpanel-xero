namespace Innovayse.Hostpanel.Plugins.Xero.OAuth;

/// <summary>One connection of <c>GET /connections</c>.</summary>
/// <param name="TenantId">The tenant id.</param>
/// <param name="TenantName">The tenant name.</param>
/// <param name="TenantType">The tenant type, <c>ORGANISATION</c> or <c>PRACTICE</c>.</param>
public sealed record XeroTenant(string TenantId, string TenantName, string TenantType)
{
    /// <summary>The tenant type of an organisation, the only kind that holds invoices.</summary>
    public const string OrganisationType = "ORGANISATION";
}
