namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>The Xero contact of a client and a fingerprint of what was last written to it, so an unchanged client is not written again.</summary>
/// <param name="ContactId">The Xero <c>ContactID</c>.</param>
/// <param name="Fingerprint">The SHA-256 of the contact as last written, or <see langword="null"/> when it was only found.</param>
public sealed record ContactRecord(string ContactId, string? Fingerprint);
