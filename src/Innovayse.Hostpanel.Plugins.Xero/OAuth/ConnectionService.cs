using Innovayse.Hostpanel.Plugins.Xero.Vendor;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.Xero.OAuth;

/// <summary>Connects the operator's Xero organisation with the OAuth 2.0 authorization code flow.</summary>
public sealed class ConnectionService
{
    /// <summary>The longest authorization code accepted.</summary>
    private const int MaxCodeLength = 2048;

    /// <summary>The issued states.</summary>
    private readonly OAuthStateStore _states;

    /// <summary>The stored connection.</summary>
    private readonly TokenStore _tokens;

    /// <summary>The identity calls.</summary>
    private readonly XeroIdentityClient _identity;

    /// <summary>The Xero addresses.</summary>
    private readonly XeroEndpoints _endpoints;

    /// <summary>The OAuth client id.</summary>
    private readonly string _clientId;

    /// <summary>The registered redirect URI.</summary>
    private readonly Uri _redirectUri;

    /// <summary>The tenant the operator picked, or <see langword="null"/>.</summary>
    private readonly string? _tenantId;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>The logger.</summary>
    private readonly ILogger _logger;

    /// <summary>Initializes the service.</summary>
    /// <param name="states">The issued states.</param>
    /// <param name="tokens">The stored connection.</param>
    /// <param name="identity">The identity calls.</param>
    /// <param name="endpoints">The Xero addresses.</param>
    /// <param name="clientId">The OAuth client id.</param>
    /// <param name="redirectUri">The registered redirect URI.</param>
    /// <param name="tenantId">The tenant the operator picked, or <see langword="null"/>.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public ConnectionService(
        OAuthStateStore states,
        TokenStore tokens,
        XeroIdentityClient identity,
        XeroEndpoints endpoints,
        string clientId,
        Uri redirectUri,
        string? tenantId,
        TimeProvider timeProvider,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(redirectUri);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _states = states;
        _tokens = tokens;
        _identity = identity;
        _endpoints = endpoints;
        _clientId = clientId;
        _redirectUri = redirectUri;
        _tenantId = tenantId;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Builds the authorize address for an administrator to open, with a fresh single-use state.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The absolute https address.</returns>
    public async Task<Uri> StartAsync(CancellationToken ct)
    {
        var state = await _states.IssueAsync(ct);
        var query = string.Join(
            '&',
            "response_type=code",
            $"client_id={Uri.EscapeDataString(_clientId)}",
            $"redirect_uri={Uri.EscapeDataString(_redirectUri.AbsoluteUri)}",
            $"scope={Uri.EscapeDataString(OAuthScopes.Requested)}",
            $"state={Uri.EscapeDataString(state)}");
        return new UriBuilder(_endpoints.AuthorizeUrl) { Query = query }.Uri;
    }

    /// <summary>Completes the flow from the callback's query values.</summary>
    /// <param name="code">The <c>code</c> value, or <see langword="null"/>.</param>
    /// <param name="state">The <c>state</c> value, or <see langword="null"/>.</param>
    /// <param name="error">The <c>error</c> value Xero sends when the administrator denied access, or <see langword="null"/>.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>How it ended. Nothing is stored unless it is <see cref="ConnectOutcome.Connected"/>.</returns>
    public async Task<ConnectOutcome> CompleteAsync(string? code, string? state, string? error, CancellationToken ct)
    {
        if (!await _states.ConsumeAsync(state, ct))
        {
            return ConnectOutcome.InvalidState;
        }

        if (!string.IsNullOrEmpty(error))
        {
            return ConnectOutcome.Denied;
        }

        if (string.IsNullOrEmpty(code) || code.Length > MaxCodeLength)
        {
            return ConnectOutcome.InvalidState;
        }

        try
        {
            var grant = await _identity.ExchangeCodeAsync(code, _redirectUri, ct);
            var tenants = await _identity.ListTenantsAsync(grant.AccessToken, ct);
            if (ChooseTenant(tenants) is not { } tenant)
            {
                return ConnectOutcome.TenantNotChosen;
            }

            await _tokens.SaveAsync(
                new TokenSet(
                    grant.AccessToken,
                    grant.RefreshToken,
                    _timeProvider.GetUtcNow().Add(grant.ExpiresIn),
                    tenant.TenantId,
                    tenant.TenantName),
                CancellationToken.None);
            _logger.LogInformation("Xero is connected to tenant {TenantId}.", tenant.TenantId);
            return ConnectOutcome.Connected;
        }
        catch (XeroApiException exception) when (exception.Fault is XeroFault.GrantRefused or XeroFault.Unauthorized or XeroFault.Rejected)
        {
            _logger.LogWarning("Xero refused the authorization code ({Fault}).", exception.Fault);
            return ConnectOutcome.GrantRefused;
        }
        catch (XeroApiException exception)
        {
            _logger.LogWarning("Xero could not be reached to complete the connection ({Fault}).", exception.Fault);
            return ConnectOutcome.VendorUnavailable;
        }
    }

    /// <summary>Reads the stored connection for the status view.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The connection, or <see langword="null"/>.</returns>
    public Task<TokenSet?> CurrentAsync(CancellationToken ct)
    {
        return _tokens.LoadAsync(ct);
    }

    /// <summary>Forgets the stored connection. The operator can also revoke the app in Xero.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when removed.</returns>
    public Task DisconnectAsync(CancellationToken ct)
    {
        return _tokens.ClearAsync(ct);
    }

    /// <summary>Picks the tenant: the configured one when set, else the only organisation.</summary>
    /// <param name="tenants">The authorised tenants.</param>
    /// <returns>The tenant, or <see langword="null"/> when none or several match.</returns>
    private XeroTenant? ChooseTenant(IReadOnlyList<XeroTenant> tenants)
    {
        var organisations = tenants
            .Where(tenant => string.Equals(tenant.TenantType, XeroTenant.OrganisationType, StringComparison.Ordinal))
            .ToList();
        if (_tenantId is not null)
        {
            return organisations.FirstOrDefault(tenant => string.Equals(tenant.TenantId, _tenantId, StringComparison.OrdinalIgnoreCase));
        }

        return organisations.Count == 1 ? organisations[0] : null;
    }
}
