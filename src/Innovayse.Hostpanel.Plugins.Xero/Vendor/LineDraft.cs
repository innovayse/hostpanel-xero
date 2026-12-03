namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>One <c>LineItem</c> of an invoice or credit note.</summary>
/// <param name="Description">The line text.</param>
/// <param name="Quantity">The quantity.</param>
/// <param name="UnitAmount">The unit amount, up to four decimals (sent with <c>unitdp=4</c>).</param>
/// <param name="DiscountRate">The discount in percent; <c>0</c> sends none.</param>
/// <param name="AccountCode">The revenue account code.</param>
/// <param name="TaxType">The Xero tax type.</param>
/// <param name="TaxAmount">The tax of the line as the panel charged it, sent so Xero's own rate never changes the total.</param>
public sealed record LineDraft(
    string Description,
    decimal Quantity,
    decimal UnitAmount,
    decimal DiscountRate,
    string AccountCode,
    string TaxType,
    decimal TaxAmount);
