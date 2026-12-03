using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Xero.Vendor;

namespace Innovayse.Hostpanel.Plugins.Xero.OAuth;

/// <summary>
/// The Xero identity calls: the authorization code and refresh token grants on <c>/connect/token</c> (client id and
/// secret in HTTP Basic), and <c>GET /connections</c>. Tokens and the client secret go only to the Xero origins and are
/// never logged or put in an exception.
/// </summary>
public sealed class XeroIdentityClient
{
    /// <summary>The token path, relative to the identity origin.</summary>
    private const string TokenPath = "connect/token";

    /// <summary>The connections path, relative to the API origin.</summary>
    private const string ConnectionsPath = "connections";

    /// <summary>The OAuth error of a refused code or refresh token.</summary>
    private const string InvalidGrant = "invalid_grant";

    /// <summary>The sender.</summary>
    private readonly XeroHttp _http;

    /// <summary>The Xero addresses.</summary>
    private readonly XeroEndpoints _endpoints;

    /// <summary>The OAuth client id.</summary>
    private readonly string _clientId;

    /// <summary>The OAuth client secret.</summary>
    private readonly string _clientSecret;

    /// <summary>Initializes the client.</summary>
    /// <param name="http">The sender.</param>
    /// <param name="endpoints">The Xero addresses.</param>
    /// <param name="clientId">The OAuth client id.</param>
    /// <param name="clientSecret">The OAuth client secret.</param>
    public XeroIdentityClient(XeroHttp http, XeroEndpoints endpoints, string clientId, string clientSecret)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientSecret);

        _http = http;
        _endpoints = endpoints;
        _clientId = clientId;
        _clientSecret = clientSecret;
    }

    /// <summary>Exchanges an authorization code for tokens.</summary>
    /// <param name="code">The code the callback received.</param>
    /// <param name="redirectUri">The redirect URI the authorize request named.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The tokens.</returns>
    /// <exception cref="XeroApiException">Thrown when the grant fails.</exception>
    public Task<TokenGrant> ExchangeCodeAsync(string code, Uri redirectUri, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(redirectUri);

        return RequestTokenAsync(
            [
                new("grant_type", "authorization_code"),
                new("code", code),
                new("redirect_uri", redirectUri.AbsoluteUri),
            ],
            ct);
    }

    /// <summary>Refreshes the access token. Xero answers a new refresh token that replaces the old one.</summary>
    /// <param name="refreshToken">The current refresh token.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The new tokens.</returns>
    /// <exception cref="XeroApiException">Thrown when the grant fails; <see cref="XeroFault.GrantRefused"/> means connect again.</exception>
    public Task<TokenGrant> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);

        return RequestTokenAsync(
            [
                new("grant_type", "refresh_token"),
                new("refresh_token", refreshToken),
            ],
            ct);
    }

    /// <summary>Lists the tenants the access token is authorised for.</summary>
    /// <param name="accessToken">The access token.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The tenants.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    public async Task<IReadOnlyList<XeroTenant>> ListTenantsAsync(string accessToken, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_endpoints.ApiOrigin, ConnectionsPath));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        var response = await _http.SendAsync(request, _endpoints.ApiOrigin, ct);
        if (response.Status is < 200 or >= 300)
        {
            throw new XeroApiException(XeroHttp.FaultOf(response.Status));
        }

        try
        {
            using var document = JsonDocument.Parse(response.Body);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new XeroApiException(XeroFault.UnreadableReply);
            }

            List<XeroTenant> tenants = [];
            foreach (var item in document.RootElement.EnumerateArray())
            {
                var id = ReadString(item, "tenantId");
                if (id is null || !Guid.TryParseExact(id, "D", out _))
                {
                    continue;
                }

                tenants.Add(new XeroTenant(id, ReadString(item, "tenantName") ?? string.Empty, ReadString(item, "tenantType") ?? string.Empty));
            }

            return tenants;
        }
        catch (JsonException)
        {
            throw new XeroApiException(XeroFault.UnreadableReply);
        }
    }

    /// <summary>Posts a token request and reads the tokens.</summary>
    /// <param name="form">The form fields.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The tokens.</returns>
    /// <exception cref="XeroApiException">Thrown when the grant fails.</exception>
    private async Task<TokenGrant> RequestTokenAsync(IEnumerable<KeyValuePair<string, string>> form, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_endpoints.IdentityOrigin, TokenPath))
        {
            Content = new FormUrlEncodedContent(form),
        };
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_clientId}:{_clientSecret}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var response = await _http.SendAsync(request, _endpoints.IdentityOrigin, ct);
        try
        {
            using var document = JsonDocument.Parse(response.Body);
            var root = document.RootElement;
            if (response.Status is < 200 or >= 300)
            {
                var error = root.ValueKind == JsonValueKind.Object ? ReadString(root, "error") : null;
                throw new XeroApiException(error == InvalidGrant ? XeroFault.GrantRefused : XeroHttp.FaultOf(response.Status));
            }

            var access = ReadString(root, "access_token");
            var refresh = ReadString(root, "refresh_token");
            if (string.IsNullOrEmpty(access)
                || string.IsNullOrEmpty(refresh)
                || !root.TryGetProperty("expires_in", out var expires)
                || !expires.TryGetInt32(out var seconds)
                || seconds <= 0)
            {
                throw new XeroApiException(XeroFault.UnreadableReply);
            }

            return new TokenGrant(access, refresh, TimeSpan.FromSeconds(seconds));
        }
        catch (JsonException)
        {
            throw new XeroApiException(response.Status is >= 200 and < 300
                ? XeroFault.UnreadableReply
                : XeroHttp.FaultOf(response.Status));
        }
    }

    /// <summary>Reads a string member of an object.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The member name.</param>
    /// <returns>The value, or <see langword="null"/> when absent or not a string.</returns>
    private static string? ReadString(JsonElement element, string name)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }
}
