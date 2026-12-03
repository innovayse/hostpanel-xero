namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>Where the sync of one panel invoice stands.</summary>
public enum SyncState
{
    /// <summary>Not everything reached Xero yet; it is retried (by the host's redelivery or a manual retry).</summary>
    Queued = 1,

    /// <summary>The contact, invoice, payment and every recorded refund are in Xero.</summary>
    Synced = 2,

    /// <summary>A step cannot succeed until the operator acts (mapping, connection, data Xero refused).</summary>
    Failed = 3,
}
