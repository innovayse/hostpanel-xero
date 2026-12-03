using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Hostpanel.Sdk.Plugins.Store;

namespace Innovayse.Hostpanel.Plugins.Xero.OAuth;

/// <summary>
/// Issues and consumes the OAuth <c>state</c> values that bind a callback to an authorize request an administrator
/// started. A state is random, single use and short lived; only its hash is stored, so the store never holds a value an
/// attacker could replay.
/// </summary>
public sealed class OAuthStateStore
{
    /// <summary>How long a state stays valid.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>The random bytes of a state.</summary>
    private const int StateBytes = 32;

    /// <summary>The longest state accepted back; a base64url of 32 bytes is 43 characters.</summary>
    private const int MaxStateLength = 64;

    /// <summary>The prefix of a state key.</summary>
    private const string Prefix = "oauth-state:";

    /// <summary>The plugin-wide store.</summary>
    private readonly IPluginStore _store;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes the store.</summary>
    /// <param name="store">The plugin-wide store.</param>
    /// <param name="timeProvider">The clock.</param>
    public OAuthStateStore(IPluginStore store, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _store = store;
        _timeProvider = timeProvider;
    }

    /// <summary>Issues a new state.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The state to put in the authorize address.</returns>
    public async Task<string> IssueAsync(CancellationToken ct)
    {
        var state = Base64Url(RandomNumberGenerator.GetBytes(StateBytes));
        var expiresAt = _timeProvider.GetUtcNow().Add(Lifetime).ToString("O", CultureInfo.InvariantCulture);
        if (_store is IPluginStoreAdvanced advanced)
        {
            await advanced.SetAsync(KeyOf(state), expiresAt, Lifetime, ct);
        }
        else
        {
            await _store.SetAsync(KeyOf(state), expiresAt, ct);
        }

        return state;
    }

    /// <summary>Consumes a state: it is valid once, before it expires.</summary>
    /// <param name="state">The state the callback received.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> when the state was issued here, is unexpired and was not used before.</returns>
    public async Task<bool> ConsumeAsync(string? state, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(state) || state.Length > MaxStateLength)
        {
            return false;
        }

        var key = KeyOf(state);
        var stored = await _store.GetAsync(key, ct);
        if (stored is null || !await _store.RemoveAsync(key, ct))
        {
            return false;
        }

        return DateTimeOffset.TryParseExact(stored, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expiresAt)
            && _timeProvider.GetUtcNow() < expiresAt;
    }

    /// <summary>Builds the store key of a state from its SHA-256 hash.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The key.</returns>
    private static string KeyOf(string state)
    {
        return Prefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(state))).ToLowerInvariant();
    }

    /// <summary>Encodes bytes as unpadded base64url.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The text.</returns>
    private static string Base64Url(byte[] bytes)
    {
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
