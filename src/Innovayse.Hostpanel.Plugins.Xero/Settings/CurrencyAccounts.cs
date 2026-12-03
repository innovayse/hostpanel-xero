namespace Innovayse.Hostpanel.Plugins.Xero.Settings;

/// <summary>The Xero accounts the operator mapped to one panel currency.</summary>
/// <param name="Currency">The ISO 4217 code, upper case.</param>
/// <param name="SalesAccountCode">The Xero revenue account code invoice and credit note lines are posted to.</param>
/// <param name="BankAccountCode">The Xero bank account code payments and refunds are recorded against.</param>
public sealed record CurrencyAccounts(string Currency, string SalesAccountCode, string BankAccountCode);
