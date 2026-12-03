using Innovayse.Hostpanel.Plugins.Xero.Vendor;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.Xero.OAuth;

/// <summary>
/// Hands out a live access token. It refreshes a token that expires within <see cref="RefreshMargin"/>, and stores the
/// rotated refresh token before anything else uses it, because Xero invalidates the old one on every refresh. Refreshes
/// are serialised in this process and, through a lease in the plugin store, across host processes.
/// </summary>
public sealed class AccessTokenProvider : IDisposable
{
    /// <summary>How long before expiry a token is refreshed.</summary>
    public static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(2);

    /// <summary>How often a refresh waits for another process's refresh to finish.</summary>
    private static readonly TimeSpan LeasePollInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>How many times it waits: about the lifetime of the lease.</summary>
    private const int LeasePolls = 180;

    /// <summary>The stored connection.</summary>
    private readonly TokenStore _tokens;

    /// <summary>The identity calls.</summary>
    private readonly XeroIdentityClient _identity;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>The logger.</summary>
    private readonly ILogger _logger;

    /// <summary>Serialises refreshes in this process.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Initializes the provider.</summary>
    /// <param name="tokens">The stored connection.</param>
    /// <param name="identity">The identity calls.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public AccessTokenProvider(TokenStore tokens, XeroIdentityClient identity, TimeProvider timeProvider, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _tokens = tokens;
        _identity = identity;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Gets a live access token.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The grant, or <see langword="null"/> when the operator has not connected Xero (or must connect again).</returns>
    /// <exception cref="XeroApiException">Thrown when a needed refresh fails for a reason other than a dead grant.</exception>
    public async Task<AccessGrant?> GetAsync(CancellationToken ct)
    {
        var tokens = await _tokens.LoadAsync(ct);
        if (tokens is null)
        {
            return null;
        }

        if (IsFresh(tokens))
        {
            return new AccessGrant(tokens.AccessToken, tokens.TenantId);
        }

        return await RefreshAsync(tokens.AccessToken, ct);
    }

    /// <summary>Refreshes after Xero refused an access token, unless another call refreshed it meanwhile.</summary>
    /// <param name="refusedAccessToken">The token Xero refused.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The new grant, or <see langword="null"/> when the operator must connect again.</returns>
    /// <exception cref="XeroApiException">Thrown when the refresh fails for a reason other than a dead grant.</exception>
    public Task<AccessGrant?> RefreshAfterRefusalAsync(string refusedAccessToken, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(refusedAccessToken);
        return RefreshAsync(refusedAccessToken, ct);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _gate.Dispose();
    }

    /// <summary>Refreshes the stored token if it is still <paramref name="staleAccessToken"/>.</summary>
    /// <param name="staleAccessToken">The token the caller saw.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The grant, or <see langword="null"/> when the operator must connect again.</returns>
    /// <exception cref="XeroApiException">Thrown when the refresh fails for a reason other than a dead grant.</exception>
    private async Task<AccessGrant?> RefreshAsync(string staleAccessToken, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        var owner = Guid.NewGuid().ToString("N");
        var leased = false;
        try
        {
            // Another host process may hold the right to refresh; wait for it, and use what it stored.
            for (var attempt = 0; attempt < LeasePolls; attempt++)
            {
                var current = await _tokens.LoadAsync(ct);
                if (current is null)
                {
                    return null;
                }

                if (HasBeenRenewed(current, staleAccessToken))
                {
                    return new AccessGrant(current.AccessToken, current.TenantId);
                }

                if (leased = await _tokens.TryAcquireRefreshLeaseAsync(owner, ct))
                {
                    break;
                }

                await Task.Delay(LeasePollInterval, _timeProvider, ct);
            }

            if (!leased)
            {
                throw new XeroApiException(XeroFault.TimedOut);
            }

            // Read again under the lease: the last holder may have just stored the rotated token.
            var tokens = await _tokens.LoadAsync(ct);
            if (tokens is null)
            {
                return null;
            }

            if (HasBeenRenewed(tokens, staleAccessToken))
            {
                return new AccessGrant(tokens.AccessToken, tokens.TenantId);
            }

            TokenGrant grant;
            try
            {
                grant = await _identity.RefreshAsync(tokens.RefreshToken, ct);
            }
            catch (XeroApiException exception) when (exception.Fault == XeroFault.GrantRefused)
            {
                _logger.LogWarning("Xero refused the refresh token; the operator must connect Xero again.");
                await _tokens.ClearAsync(ct);
                return null;
            }

            // Xero has already invalidated the old refresh token (after its 30 minute grace), so the new one is stored
            // before anything else runs, and a cancellation can no longer stop the write.
            var renewed = tokens with
            {
                AccessToken = grant.AccessToken,
                RefreshToken = grant.RefreshToken,
                AccessExpiresAt = _timeProvider.GetUtcNow().Add(grant.ExpiresIn),
            };
            await _tokens.SaveAsync(renewed, CancellationToken.None);
            return new AccessGrant(renewed.AccessToken, renewed.TenantId);
        }
        finally
        {
            if (leased)
            {
                await _tokens.ReleaseRefreshLeaseAsync(owner, CancellationToken.None);
            }

            _gate.Release();
        }
    }

    /// <summary>Whether someone else already replaced the token the caller saw with a usable one.</summary>
    /// <param name="tokens">The stored connection.</param>
    /// <param name="staleAccessToken">The token the caller saw.</param>
    /// <returns><see langword="true"/> when the stored token differs and is still fresh.</returns>
    private bool HasBeenRenewed(TokenSet tokens, string staleAccessToken)
    {
        return !string.Equals(tokens.AccessToken, staleAccessToken, StringComparison.Ordinal) && IsFresh(tokens);
    }

    /// <summary>Whether a stored access token is still usable for a while.</summary>
    /// <param name="tokens">The stored connection.</param>
    /// <returns><see langword="true"/> when it expires later than the margin.</returns>
    private bool IsFresh(TokenSet tokens)
    {
        return tokens.AccessExpiresAt - RefreshMargin > _timeProvider.GetUtcNow();
    }
}
