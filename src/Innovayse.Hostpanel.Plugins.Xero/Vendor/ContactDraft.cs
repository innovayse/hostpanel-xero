namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>A Xero contact to create or update. Only what the panel shares about the client is held.</summary>
/// <param name="Name">The contact name, unique in Xero.</param>
/// <param name="ContactNumber">The number the plugin finds the contact by.</param>
/// <param name="Email">The billing e-mail address, or <see langword="null"/>.</param>
/// <param name="TaxNumber">The tax registration number, or <see langword="null"/>.</param>
/// <param name="Address">The billing address, or <see langword="null"/>.</param>
public sealed record ContactDraft(string Name, string ContactNumber, string? Email, string? TaxNumber, AddressDraft? Address);
