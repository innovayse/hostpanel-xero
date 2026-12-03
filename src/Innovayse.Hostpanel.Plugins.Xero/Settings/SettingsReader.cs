using Innovayse.Hostpanel.Plugins.Xero.Security;
using Microsoft.Extensions.Configuration;

namespace Innovayse.Hostpanel.Plugins.Xero.Settings;

/// <summary>Reads and validates the plugin settings. A message names the setting, never its value.</summary>
public static class SettingsReader
{
    /// <summary>The longest credential accepted; a longer value is a paste mistake.</summary>
    private const int MaxCredentialLength = 256;

    /// <summary>Reads the settings.</summary>
    /// <param name="configuration">The plugin configuration.</param>
    /// <returns>The validated settings.</returns>
    /// <exception cref="InvalidOperationException">Thrown when a setting is missing or invalid.</exception>
    public static XeroSettings Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var clientId = ReadCredential(configuration, SettingKeys.ClientId);
        var clientSecret = ReadCredential(configuration, SettingKeys.ClientSecret);
        var webhookKey = ReadCredential(configuration, SettingKeys.WebhookKey);
        var tokenKey = ReadCredential(configuration, SettingKeys.TokenKey);
        if (!TokenProtector.IsValidKey(tokenKey))
        {
            throw new InvalidOperationException($"The '{SettingKeys.TokenKey}' setting must be 32 random bytes in base64.");
        }

        var redirectText = configuration[SettingKeys.PathOf(SettingKeys.RedirectUri)]?.Trim();
        if (!Uri.TryCreate(redirectText, UriKind.Absolute, out var redirectUri)
            || redirectUri.Scheme != Uri.UriSchemeHttps
            || redirectUri.UserInfo.Length != 0
            || redirectUri.Fragment.Length != 0)
        {
            throw new InvalidOperationException($"The '{SettingKeys.RedirectUri}' setting must be an absolute https address.");
        }

        var tenantId = configuration[SettingKeys.PathOf(SettingKeys.TenantId)]?.Trim();
        if (string.IsNullOrEmpty(tenantId))
        {
            tenantId = null;
        }
        else if (!Guid.TryParseExact(tenantId, "D", out _))
        {
            throw new InvalidOperationException($"The '{SettingKeys.TenantId}' setting must be a Xero tenant id (a GUID).");
        }

        AccountMap accounts;
        try
        {
            accounts = AccountMapParser.Parse(configuration[SettingKeys.PathOf(SettingKeys.AccountMap)] ?? string.Empty);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException($"The '{SettingKeys.AccountMap}' setting is invalid. {exception.Message}");
        }

        TaxMap taxes;
        try
        {
            taxes = TaxMapParser.Parse(configuration[SettingKeys.PathOf(SettingKeys.TaxMap)] ?? string.Empty);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException($"The '{SettingKeys.TaxMap}' setting is invalid. {exception.Message}");
        }

        return new XeroSettings(clientId, clientSecret, redirectUri, webhookKey, tokenKey, tenantId, accounts, taxes);
    }

    /// <summary>Reads a required credential: visible ASCII, no white space.</summary>
    /// <param name="configuration">The plugin configuration.</param>
    /// <param name="key">The setting key.</param>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">Thrown when it is missing or malformed.</exception>
    private static string ReadCredential(IConfiguration configuration, string key)
    {
        var value = configuration[SettingKeys.PathOf(key)]?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > MaxCredentialLength || !value.All(IsVisibleAscii))
        {
            throw new InvalidOperationException($"The '{key}' setting is missing or malformed.");
        }

        return value;
    }

    /// <summary>Whether a character is visible ASCII.</summary>
    /// <param name="character">The character.</param>
    /// <returns><see langword="true"/> for a visible ASCII character.</returns>
    private static bool IsVisibleAscii(char character)
    {
        return character is > ' ' and <= '~';
    }
}
