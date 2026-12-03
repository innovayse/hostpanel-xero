namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>A payment against an invoice, or a cash refund against a credit note.</summary>
/// <param name="DocumentId">The <c>InvoiceID</c> or <c>CreditNoteID</c>.</param>
/// <param name="IsRefund"><see langword="true"/> to pay out a credit note, <see langword="false"/> to pay an invoice.</param>
/// <param name="BankAccountCode">The bank account code.</param>
/// <param name="Date">The payment date.</param>
/// <param name="Amount">The amount.</param>
/// <param name="Reference">The reference shown in Xero.</param>
public sealed record PaymentDraft(
    string DocumentId,
    bool IsRefund,
    string BankAccountCode,
    DateOnly Date,
    decimal Amount,
    string Reference);
