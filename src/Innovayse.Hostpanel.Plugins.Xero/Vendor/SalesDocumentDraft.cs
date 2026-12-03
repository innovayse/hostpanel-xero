namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>An authorised sales invoice (<c>ACCREC</c>) or sales credit note (<c>ACCRECCREDIT</c>) to write.</summary>
/// <param name="ContactId">The Xero contact.</param>
/// <param name="Number">The <c>InvoiceNumber</c> or <c>CreditNoteNumber</c>, built from the panel id so it is unique.</param>
/// <param name="Reference">The reference shown in Xero.</param>
/// <param name="Date">The document date.</param>
/// <param name="DueDate">The due date of an invoice, or <see langword="null"/>.</param>
/// <param name="Currency">The ISO 4217 code.</param>
/// <param name="LineAmounts">How line amounts relate to tax.</param>
/// <param name="Lines">The lines.</param>
public sealed record SalesDocumentDraft(
    string ContactId,
    string Number,
    string Reference,
    DateOnly Date,
    DateOnly? DueDate,
    string Currency,
    LineAmountMode LineAmounts,
    IReadOnlyList<LineDraft> Lines);
