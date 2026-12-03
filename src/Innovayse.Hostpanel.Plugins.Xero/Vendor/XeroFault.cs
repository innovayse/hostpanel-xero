namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>Why a Xero call failed. Each value is safe to log and to show: none carries vendor text.</summary>
public enum XeroFault
{
    /// <summary>The connection was refused, dropped or failed TLS.</summary>
    Transport = 1,

    /// <summary>The call did not finish before its deadline.</summary>
    TimedOut = 2,

    /// <summary>Xero refused the access token or the client credentials (401 or 403).</summary>
    Unauthorized = 3,

    /// <summary>Xero refused the call for the rate limit (429).</summary>
    RateLimited = 4,

    /// <summary>Xero refused the document (400 or another 4xx): retrying the same data will not help.</summary>
    Rejected = 5,

    /// <summary>Xero answered with a 5xx status.</summary>
    ServerError = 6,

    /// <summary>The answer was not the documented JSON, came from another origin, was a redirect or was too large.</summary>
    UnreadableReply = 7,

    /// <summary>The operator has not connected Xero, or must connect it again.</summary>
    NotConnected = 8,

    /// <summary>Xero refused the refresh token or the authorization code (<c>invalid_grant</c>): only a new connection helps.</summary>
    GrantRefused = 9,
}
