using System.Text.Json;
using Hostpanel.Sdk.Plugins.Store;
using Innovayse.Hostpanel.Plugins.Xero.Security;

namespace Innovayse.Hostpanel.Plugins.Xero.OAuth;

/// <summary>Keeps the one Xero connection in the plugin-wide store, encrypted with <see cref="TokenProtector"/>.</summary>
public sealed class TokenStore
{
    /// <summary>The store key of the connection.</summary>
    private const string ConnectionKey = "connection";

    /// <summary>The store key of the refresh lease.</summary>
    private const string RefreshLeaseKey = "connection-refresh";

    /// <summary>How long a refresh lease lives if its holder dies before releasing it; longer than one Xero call.</summary>
    private static readonly TimeSpan RefreshLeaseLifetime = TimeSpan.FromSeconds(45);

    /// <summary>The plugin-wide store.</summary>
    private readonly IPluginStore _store;

    /// <summary>The encryption of the stored value.</summary>
    private readonly TokenProtector _protector;

    /// <summary>Initializes the store.</summary>
    /// <param name="store">The plugin-wide store.</param>
    /// <param name="protector">The encryption of the stored value.</param>
    public TokenStore(IPluginStore store, TokenProtector protector)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(protector);

        _store = store;
        _protector = protector;
    }

    /// <summary>Reads the connection.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The connection, or <see langword="null"/> when none is stored or it does not decrypt.</returns>
    public async Task<TokenSet?> LoadAsync(CancellationToken ct)
    {
        var stored = await _store.GetAsync(ConnectionKey, ct);
        if (stored is null || _protector.Unprotect(stored) is not { } json)
        {
            return null;
        }

        try
        {
            var tokens = JsonSerializer.Deserialize<TokenSet>(json);
            return tokens is { AccessToken.Length: > 0, RefreshToken.Length: > 0, TenantId.Length: > 0 } ? tokens : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Writes the connection, replacing the earlier one.</summary>
    /// <param name="tokens">The connection.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when written.</returns>
    public Task SaveAsync(TokenSet tokens, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        return _store.SetAsync(ConnectionKey, _protector.Protect(JsonSerializer.Serialize(tokens)), ct);
    }

    /// <summary>
    /// Takes the right to refresh the tokens, so that two host processes never spend the same refresh token. Without the
    /// host's conditional write there is no cross-process claim and the caller is alone as far as this store can tell.
    /// </summary>
    /// <param name="owner">A value unique to the caller, to release only its own lease.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> when the caller may refresh now.</returns>
    public Task<bool> TryAcquireRefreshLeaseAsync(string owner, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(owner);
        return _store is IPluginStoreAdvanced advanced
            ? advanced.SetIfAbsentAsync(RefreshLeaseKey, owner, RefreshLeaseLifetime, ct)
            : Task.FromResult(true);
    }

    /// <summary>Gives the refresh lease back, when the caller still holds it.</summary>
    /// <param name="owner">The value the caller took the lease with.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when released.</returns>
    public async Task ReleaseRefreshLeaseAsync(string owner, CancellationToken ct)
    {
        if (_store is IPluginStoreAdvanced && string.Equals(await _store.GetAsync(RefreshLeaseKey, ct), owner, StringComparison.Ordinal))
        {
            _ = await _store.RemoveAsync(RefreshLeaseKey, ct);
        }
    }

    /// <summary>Removes the connection.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when removed.</returns>
    public Task ClearAsync(CancellationToken ct)
    {
        return _store.RemoveAsync(ConnectionKey, ct);
    }
}
