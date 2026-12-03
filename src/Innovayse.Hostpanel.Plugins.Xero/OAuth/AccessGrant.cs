using Hostpanel.Sdk.Plugins.Diagnostics;

namespace Innovayse.Hostpanel.Plugins.Xero.OAuth;

/// <summary>What an Accounting API call needs: a live access token and the tenant. The token prints as <c>***</c>.</summary>
/// <param name="AccessToken">The access token.</param>
/// <param name="TenantId">The tenant id.</param>
public sealed partial record AccessGrant([property: SecretMember] string AccessToken, string TenantId);
