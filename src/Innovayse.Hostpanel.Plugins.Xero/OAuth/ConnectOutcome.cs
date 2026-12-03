namespace Innovayse.Hostpanel.Plugins.Xero.OAuth;

/// <summary>How an OAuth callback ended.</summary>
public enum ConnectOutcome
{
    /// <summary>The tokens and the tenant are stored.</summary>
    Connected = 1,

    /// <summary>The state was unknown, used or expired, or the code was missing: nothing changed.</summary>
    InvalidState = 2,

    /// <summary>The administrator denied access at Xero.</summary>
    Denied = 3,

    /// <summary>Xero refused the code.</summary>
    GrantRefused = 4,

    /// <summary>No authorised organisation matches: none, or several and no <c>tenantId</c> setting picks one.</summary>
    TenantNotChosen = 5,

    /// <summary>Xero could not be reached; the administrator can start again.</summary>
    VendorUnavailable = 6,
}
