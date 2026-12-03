using Hostpanel.Sdk.Plugins.Enums;

namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>
/// Thrown from a billing event whose document is not fully in Xero yet, so the host keeps the delivery and redelivers it
/// with back-off. The message holds the kind, the id and the state only.
/// </summary>
public sealed class XeroSyncPendingException : Exception
{
    /// <summary>Initializes the exception.</summary>
    /// <param name="kind">The document kind.</param>
    /// <param name="documentId">The panel document id.</param>
    /// <param name="state">The sync state.</param>
    /// <param name="errorCode">The last error code, or <see langword="null"/>.</param>
    public XeroSyncPendingException(BillingDocumentKind kind, int documentId, SyncState state, string? errorCode)
        : base($"{kind} {documentId} is not fully synced to Xero ({state}, {errorCode ?? "none"}).")
    {
        Kind = kind;
        DocumentId = documentId;
        State = state;
        ErrorCode = errorCode;
    }

    /// <summary>Gets the document kind.</summary>
    public BillingDocumentKind Kind { get; }

    /// <summary>Gets the panel document id.</summary>
    public int DocumentId { get; }

    /// <summary>Gets the sync state.</summary>
    public SyncState State { get; }

    /// <summary>Gets the last error code, or <see langword="null"/>.</summary>
    public string? ErrorCode { get; }
}
