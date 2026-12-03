using Hostpanel.Sdk.Plugins.Diagnostics;

namespace Innovayse.Hostpanel.Plugins.Xero.OAuth;

/// <summary>The stored connection: tokens and the tenant they act on. Both tokens print as <c>***</c>.</summary>
/// <param name="AccessToken">The access token.</param>
/// <param name="RefreshToken">The current refresh token.</param>
/// <param name="AccessExpiresAt">When the access token expires.</param>
/// <param name="TenantId">The Xero tenant id sent as <c>xero-tenant-id</c>.</param>
/// <param name="TenantName">The organisation name, shown on the connection page.</param>
public sealed partial record TokenSet(
    [property: SecretMember] string AccessToken,
    [property: SecretMember] string RefreshToken,
    DateTimeOffset AccessExpiresAt,
    string TenantId,
    string TenantName);
