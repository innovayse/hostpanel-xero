using Hostpanel.Sdk.Plugins.Enums;

namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>
/// What the plugin knows of one panel document and of its counterpart in Xero. It holds amounts and ids only, no personal
/// data. Each Xero id is written as soon as its step succeeds, so a retry resumes where the last attempt stopped.
/// </summary>
/// <param name="Kind">Invoice or credit note.</param>
/// <param name="DocumentId">The panel document id.</param>
/// <param name="ClientId">The panel client id.</param>
/// <param name="Currency">The ISO 4217 code of the document.</param>
/// <param name="WrittenVersion">The highest <c>BillingDocument.Version</c> applied to Xero; a lower one is stale and ignored.</param>
/// <param name="XeroId">The Xero invoice or credit note, once created.</param>
/// <param name="ContentHash">A fingerprint of the invoice as last written to Xero, so an event that changes nothing in it (a payment) writes no invoice.</param>
/// <param name="VoidDone">Whether the voiding of the document reached Xero (or there was nothing to void).</param>
/// <param name="Payments">The payments and reversals of an invoice, in the order they happened.</param>
/// <param name="Refunds">The refunds of an invoice, in the order they happened.</param>
/// <param name="State">The sync state.</param>
/// <param name="Attempts">How many sync attempts ran.</param>
/// <param name="LastError">The last error, cleared once synced.</param>
/// <param name="UpdatedAt">When the record last changed.</param>
public sealed record SyncRecord(
    BillingDocumentKind Kind,
    int DocumentId,
    int ClientId,
    string Currency,
    long WrittenVersion,
    string? XeroId,
    string? ContentHash,
    bool VoidDone,
    IReadOnlyList<PaymentEntry> Payments,
    IReadOnlyList<RefundEntry> Refunds,
    SyncState State,
    int Attempts,
    SyncError? LastError,
    DateTimeOffset UpdatedAt)
{
    /// <summary>Whether every step of the document reached Xero.</summary>
    /// <param name="voided">Whether the document is voided in the panel.</param>
    /// <returns><see langword="true"/> when nothing is left to write.</returns>
    public bool IsComplete(bool voided)
    {
        return voided
            ? VoidDone
            : XeroId is not null && Payments.All(payment => payment.Done) && Refunds.All(refund => refund.PaymentDone);
    }
}
