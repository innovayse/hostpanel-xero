using System.Globalization;
using Hostpanel.Sdk.Plugins.Accounting;

namespace Innovayse.Hostpanel.Plugins.Xero.Settings;

/// <summary>
/// One tax as the host charges it, reduced to what identifies it: its name, rate and jurisdiction. The operator maps a
/// set of these (one for an ordinary line, several for a line that carries more than one tax) to a Xero tax type.
/// </summary>
/// <param name="Name">The tax name as the host names it, trimmed.</param>
/// <param name="Rate">The rate in percent.</param>
/// <param name="Jurisdiction">The ISO 3166-1 alpha-2 country code, optionally with <c>-</c> and a region, or <see langword="null"/> when the host records none.</param>
public sealed record TaxRule(string Name, decimal Rate, string? Jurisdiction)
{
    /// <summary>Gets a key that is equal for two rules of the same tax: names compare without case, rates by value.</summary>
    public string Key => string.Create(
        CultureInfo.InvariantCulture,
        $"{Name.ToUpperInvariant()}|{Rate.ToString("0.####", CultureInfo.InvariantCulture)}|{Jurisdiction?.ToUpperInvariant()}");

    /// <summary>Reads the identifying members of a tax charged on a document line.</summary>
    /// <param name="tax">The tax.</param>
    /// <returns>The rule that identifies it.</returns>
    public static TaxRule Of(BillingTaxLine tax)
    {
        ArgumentNullException.ThrowIfNull(tax);
        return new TaxRule(tax.Name.Trim(), tax.Rate, string.IsNullOrWhiteSpace(tax.Jurisdiction) ? null : tax.Jurisdiction.Trim());
    }

    /// <summary>Describes the tax for the administrator, for example <c>VAT 20% GB</c>.</summary>
    /// <returns>The text.</returns>
    public override string ToString()
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Name} {Rate.ToString("0.####", CultureInfo.InvariantCulture)}%{(Jurisdiction is null ? string.Empty : " " + Jurisdiction)}");
    }
}
