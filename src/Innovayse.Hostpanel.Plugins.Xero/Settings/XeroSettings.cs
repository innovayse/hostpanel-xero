using Hostpanel.Sdk.Plugins.Diagnostics;

namespace Innovayse.Hostpanel.Plugins.Xero.Settings;

/// <summary>The validated operator settings. Secrets print as <c>***</c>.</summary>
/// <param name="ClientId">The OAuth client id.</param>
/// <param name="ClientSecret">The OAuth client secret.</param>
/// <param name="RedirectUri">The registered redirect URI (https).</param>
/// <param name="WebhookKey">The webhook signing key.</param>
/// <param name="TokenKey">The base64 AES-256 key of the stored tokens.</param>
/// <param name="TenantId">The tenant to use when several are authorised, or <see langword="null"/>.</param>
/// <param name="Accounts">The account mapping.</param>
/// <param name="Taxes">The mapping of panel taxes to Xero tax types.</param>
public sealed partial record XeroSettings(
    string ClientId,
    [property: SecretMember] string ClientSecret,
    Uri RedirectUri,
    [property: SecretMember] string WebhookKey,
    [property: SecretMember] string TokenKey,
    string? TenantId,
    AccountMap Accounts,
    TaxMap Taxes);
