namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>One refund of a panel invoice and how far it reached Xero.</summary>
/// <param name="RefundId">The panel id of the refund; part of the credit note number and of every key of the refund.</param>
/// <param name="Amount">What this refund returned, tax included.</param>
/// <param name="RefundedAt">When the refund was recorded in the panel.</param>
/// <param name="HostCreditNoteId">The panel credit note issued for the refund, or <see langword="null"/> when none was.</param>
/// <param name="XeroCreditNoteId">The Xero credit note the cash refund is paid against, once known.</param>
/// <param name="PaymentDone">Whether the cash refund of the credit note is recorded.</param>
public sealed record RefundEntry(
    int RefundId,
    decimal Amount,
    DateTimeOffset RefundedAt,
    int? HostCreditNoteId,
    string? XeroCreditNoteId,
    bool PaymentDone);
