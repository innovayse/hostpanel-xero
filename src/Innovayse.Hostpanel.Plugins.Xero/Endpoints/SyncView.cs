using System.Text.Json.Serialization;
using Innovayse.Hostpanel.Plugins.Xero.Sync;

namespace Innovayse.Hostpanel.Plugins.Xero.Endpoints;

/// <summary>The sync state of one invoice or credit note as the admin page shows it.</summary>
/// <param name="DocumentId">The panel document id.</param>
/// <param name="State"><c>queued</c>, <c>synced</c> or <c>failed</c>.</param>
/// <param name="Attempts">How many attempts ran.</param>
/// <param name="LastError">The last error code, or <see langword="null"/>.</param>
/// <param name="Detail">Why, in short (Xero text, the unmapped tax), or <see langword="null"/>.</param>
/// <param name="LastErrorAt">When the last error happened, or <see langword="null"/>.</param>
/// <param name="XeroId">The Xero invoice or credit note id, or <see langword="null"/>.</param>
/// <param name="WrittenVersion">The highest panel document version written to Xero.</param>
/// <param name="Payments">How many payments and reversals the plugin recorded.</param>
/// <param name="PaymentsSynced">How many of them are in Xero.</param>
/// <param name="UnmatchedReversals">How many reversals need the administrator.</param>
/// <param name="Refunds">How many refunds the plugin recorded.</param>
/// <param name="RefundsSynced">How many refunds are fully in Xero.</param>
/// <param name="UpdatedAt">When the record last changed.</param>
public sealed record SyncView(
    [property: JsonPropertyName("documentId")] int DocumentId,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("attempts")] int Attempts,
    [property: JsonPropertyName("lastError")] string? LastError,
    [property: JsonPropertyName("detail")] string? Detail,
    [property: JsonPropertyName("lastErrorAt")] DateTimeOffset? LastErrorAt,
    [property: JsonPropertyName("xeroId")] string? XeroId,
    [property: JsonPropertyName("writtenVersion")] long WrittenVersion,
    [property: JsonPropertyName("payments")] int Payments,
    [property: JsonPropertyName("paymentsSynced")] int PaymentsSynced,
    [property: JsonPropertyName("unmatchedReversals")] int UnmatchedReversals,
    [property: JsonPropertyName("refunds")] int Refunds,
    [property: JsonPropertyName("refundsSynced")] int RefundsSynced,
    [property: JsonPropertyName("updatedAt")] DateTimeOffset UpdatedAt)
{
    /// <summary>Builds the view of a record.</summary>
    /// <param name="record">The record.</param>
    /// <returns>The view.</returns>
    public static SyncView From(SyncRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var state = record.State switch
        {
            SyncState.Synced => "synced",
            SyncState.Failed => "failed",
            _ => "queued",
        };
        return new SyncView(
            record.DocumentId,
            state,
            record.Attempts,
            record.LastError?.Code,
            record.LastError?.Detail,
            record.LastError?.At,
            record.XeroId,
            record.WrittenVersion,
            record.Payments.Count,
            record.Payments.Count(payment => payment.Done),
            record.Payments.Count(payment => payment.Unmatched),
            record.Refunds.Count,
            record.Refunds.Count(refund => refund.PaymentDone),
            record.UpdatedAt);
    }
}
