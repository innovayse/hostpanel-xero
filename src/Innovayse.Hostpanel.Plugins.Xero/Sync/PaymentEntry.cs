namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>One panel payment or reversal of an invoice and how far it reached Xero.</summary>
/// <param name="PaymentId">The panel id of the entry.</param>
/// <param name="IsReversal">Whether the entry takes back an earlier payment.</param>
/// <param name="Amount">The amount, positive.</param>
/// <param name="XeroPaymentId">The Xero payment, once a payment is created; always <see langword="null"/> for a reversal.</param>
/// <param name="ReversedBy">For a payment that a reversal took back, the panel id of that reversal.</param>
/// <param name="Done">Whether the entry is in Xero (or, for an unmatched reversal, settled as far as the plugin can).</param>
/// <param name="Unmatched">Whether a reversal could not be tied to exactly one payment, so it needs the administrator.</param>
public sealed record PaymentEntry(
    int PaymentId,
    bool IsReversal,
    decimal Amount,
    string? XeroPaymentId,
    int? ReversedBy,
    bool Done,
    bool Unmatched);
