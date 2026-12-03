using Hostpanel.Sdk.Plugins.Diagnostics;

namespace Innovayse.Hostpanel.Plugins.Xero.OAuth;

/// <summary>The tokens the Xero token endpoint answered. Both tokens print as <c>***</c>.</summary>
/// <param name="AccessToken">The access token.</param>
/// <param name="RefreshToken">The new refresh token; Xero rotates it on every refresh, so the old one is dead.</param>
/// <param name="ExpiresIn">The access token lifetime.</param>
public sealed partial record TokenGrant(
    [property: SecretMember] string AccessToken,
    [property: SecretMember] string RefreshToken,
    TimeSpan ExpiresIn);
