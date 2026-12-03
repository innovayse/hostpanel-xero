namespace Innovayse.Hostpanel.Plugins.Xero.Settings;

/// <summary>The setting keys of <c>plugin.json</c> and where the host puts them in the plugin configuration.</summary>
public static class SettingKeys
{
    /// <summary>The plugin id, as in <c>plugin.json</c>.</summary>
    public const string PluginId = "xero";

    /// <summary>The OAuth client id of the operator's Xero app.</summary>
    public const string ClientId = "clientId";

    /// <summary>The OAuth client secret of the operator's Xero app.</summary>
    public const string ClientSecret = "clientSecret";

    /// <summary>The redirect URI registered on the Xero app: the public address of the OAuth callback route.</summary>
    public const string RedirectUri = "redirectUri";

    /// <summary>The webhook signing key Xero shows for the app's webhook subscription.</summary>
    public const string WebhookKey = "webhookKey";

    /// <summary>The base64 AES-256 key the stored OAuth tokens are encrypted with.</summary>
    public const string TokenKey = "tokenKey";

    /// <summary>The Xero tenant (organisation) id to use when the operator authorises more than one.</summary>
    public const string TenantId = "tenantId";

    /// <summary>The per-currency account mapping.</summary>
    public const string AccountMap = "accountMap";

    /// <summary>The mapping of panel taxes to Xero tax types.</summary>
    public const string TaxMap = "taxMap";

    /// <summary>Builds the configuration path the host gives a setting under.</summary>
    /// <param name="key">The setting key.</param>
    /// <returns>The configuration path.</returns>
    public static string PathOf(string key)
    {
        return $"integration:{PluginId}:{key}";
    }
}
