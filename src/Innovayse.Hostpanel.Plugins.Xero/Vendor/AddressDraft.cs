namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>The street address of a Xero contact; every part may be absent.</summary>
/// <param name="Line1">The first street line.</param>
/// <param name="Line2">The second street line.</param>
/// <param name="City">The city.</param>
/// <param name="Region">The state, province or region.</param>
/// <param name="PostalCode">The postal code.</param>
/// <param name="Country">The country as the panel records it (an ISO 3166-1 alpha-2 code).</param>
public sealed record AddressDraft(string? Line1, string? Line2, string? City, string? Region, string? PostalCode, string? Country);
