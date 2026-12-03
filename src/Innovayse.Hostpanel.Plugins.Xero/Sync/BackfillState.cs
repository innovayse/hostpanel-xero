namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>Where a backfill is: credit notes first (refunds wait for them), then invoices.</summary>
public enum BackfillPhase
{
    /// <summary>Reading credit notes.</summary>
    CreditNotes = 1,

    /// <summary>Reading invoices.</summary>
    Invoices = 2,

    /// <summary>Every document was read.</summary>
    Done = 3,
}

/// <summary>
/// The persisted checkpoint of a backfill. It holds the host cursor of the next page and counts only, so a backfill that
/// stops (an outage, a timeout, a restart of the host) continues at the page it had not finished.
/// </summary>
/// <param name="Phase">What is being read.</param>
/// <param name="Cursor">The host cursor of the next page, or <see langword="null"/> for the first page of the phase.</param>
/// <param name="ChangedSince">Only documents changed at or after this moment are read, or <see langword="null"/> for all.</param>
/// <param name="Documents">How many documents were read.</param>
/// <param name="Synced">How many of them are fully in Xero.</param>
/// <param name="Stale">How many were older than what Xero already holds.</param>
/// <param name="Queued">How many wait for Xero to be reachable or for a document they depend on.</param>
/// <param name="Failed">How many need the administrator (a mapping, the connection, data Xero refused).</param>
/// <param name="StartedAt">When the backfill started.</param>
/// <param name="UpdatedAt">When the checkpoint last moved.</param>
public sealed record BackfillState(
    BackfillPhase Phase,
    string? Cursor,
    DateTimeOffset? ChangedSince,
    int Documents,
    int Synced,
    int Stale,
    int Queued,
    int Failed,
    DateTimeOffset StartedAt,
    DateTimeOffset UpdatedAt)
{
    /// <summary>Starts a backfill at the first page of the first phase.</summary>
    /// <param name="changedSince">Only documents changed at or after this moment, or <see langword="null"/> for all.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The checkpoint.</returns>
    public static BackfillState Start(DateTimeOffset? changedSince, DateTimeOffset now)
    {
        return new BackfillState(BackfillPhase.CreditNotes, null, changedSince, 0, 0, 0, 0, 0, now, now);
    }
}
