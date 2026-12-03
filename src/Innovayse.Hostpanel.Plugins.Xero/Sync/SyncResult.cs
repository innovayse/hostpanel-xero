namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>What applying one document to Xero came to.</summary>
/// <param name="Record">The record after the attempt, or the stored one when the document was stale.</param>
/// <param name="Stale">Whether the document was older than what Xero already holds, so nothing was written.</param>
public sealed record SyncResult(SyncRecord Record, bool Stale)
{
    /// <summary>Gets whether the host should deliver the event again: the document is not in Xero and retrying can change that.</summary>
    public bool MustRetry =>
        !Stale
        && Record.State != SyncState.Synced
        && !(Record.State == SyncState.Failed && SyncErrorCodes.IsTerminal(Record.LastError?.Code));
}
