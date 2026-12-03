using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Host;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>
/// Loads the billing documents that existed before the plugin was enabled, or repairs a gap after an outage, by reading
/// them page by page through <see cref="IPluginHostBillingDocumentsApi"/>. One call handles one page and then saves the
/// host cursor, so the work continues where it stopped whatever interrupts it. Credit notes are read first because a
/// refund is paid against its credit note. Documents are applied like events: a document older than what Xero already
/// holds is skipped, so a page read while events arrive never overwrites a newer state.
/// </summary>
public sealed class BackfillService : IDisposable
{
    /// <summary>How many documents one page holds; small enough for one call to finish in time.</summary>
    public const int PageSize = 20;

    /// <summary>The checkpoint store.</summary>
    private readonly SyncRecordStore _records;

    /// <summary>The document sync.</summary>
    private readonly InvoiceSyncService _sync;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>The logger.</summary>
    private readonly ILogger _logger;

    /// <summary>Allows one backfill call at a time in this process.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Initializes the service.</summary>
    /// <param name="records">The checkpoint store.</param>
    /// <param name="sync">The document sync.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public BackfillService(SyncRecordStore records, InvoiceSyncService sync, TimeProvider timeProvider, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(sync);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _records = records;
        _sync = sync;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Reads the checkpoint.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The checkpoint, or <see langword="null"/> when no backfill ever started.</returns>
    public Task<BackfillState?> GetAsync(CancellationToken ct)
    {
        return _records.GetBackfillAsync(ct);
    }

    /// <summary>Starts a backfill over, from the first page.</summary>
    /// <param name="changedSince">Only documents changed at or after this moment, or <see langword="null"/> for all.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The new checkpoint, or <see langword="null"/> when a page is being processed right now.</returns>
    public async Task<BackfillState?> RestartAsync(DateTimeOffset? changedSince, CancellationToken ct)
    {
        if (!await _gate.WaitAsync(TimeSpan.Zero, ct))
        {
            return null;
        }

        try
        {
            var state = BackfillState.Start(changedSince?.ToUniversalTime(), _timeProvider.GetUtcNow());
            await _records.SaveBackfillAsync(state, ct);
            return state;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Processes the next page of the backfill, starting one when none exists, and saves the checkpoint.</summary>
    /// <param name="api">The host API of the admin call.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The checkpoint after the page, or <see langword="null"/> when another page is being processed right now.</returns>
    /// <exception cref="PluginHostAccessException">Thrown when the host refuses to read billing documents.</exception>
    public async Task<BackfillState?> RunPageAsync(IPluginHostBillingDocumentsApi api, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(api);

        if (!await _gate.WaitAsync(TimeSpan.Zero, ct))
        {
            return null;
        }

        try
        {
            var state = await _records.GetBackfillAsync(ct) ?? BackfillState.Start(null, _timeProvider.GetUtcNow());
            if (state.Phase == BackfillPhase.Done)
            {
                return state;
            }

            var kind = state.Phase == BackfillPhase.CreditNotes ? BillingDocumentKind.CreditNote : BillingDocumentKind.Invoice;
            var page = await api.GetBillingDocumentsAsync(
                new BillingDocumentQuery(kind, state.ChangedSince, state.Cursor, PageSize), ct);
            foreach (var document in page.Documents)
            {
                state = Count(state, await _sync.ApplyAsync(document, ct));
            }

            state = Advance(state, page.NextCursor) with { UpdatedAt = _timeProvider.GetUtcNow() };
            await _records.SaveBackfillAsync(state, ct);
            _logger.LogInformation(
                "Backfill read {Documents} documents so far ({Phase}).", state.Documents, state.Phase);
            return state;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _gate.Dispose();
    }

    /// <summary>Adds one applied document to the counts.</summary>
    /// <param name="state">The checkpoint.</param>
    /// <param name="result">What applying the document came to.</param>
    /// <returns>The checkpoint.</returns>
    private static BackfillState Count(BackfillState state, SyncResult result)
    {
        state = state with { Documents = state.Documents + 1 };
        if (result.Stale)
        {
            return state with { Stale = state.Stale + 1 };
        }

        return result.Record.State switch
        {
            SyncState.Synced => state with { Synced = state.Synced + 1 },
            SyncState.Failed => state with { Failed = state.Failed + 1 },
            _ => state with { Queued = state.Queued + 1 },
        };
    }

    /// <summary>Moves the checkpoint to the next page, or to the next phase after the last page.</summary>
    /// <param name="state">The checkpoint.</param>
    /// <param name="nextCursor">The cursor of the next page, or <see langword="null"/> after the last page.</param>
    /// <returns>The checkpoint.</returns>
    private static BackfillState Advance(BackfillState state, string? nextCursor)
    {
        if (nextCursor is not null)
        {
            return state with { Cursor = nextCursor };
        }

        return state.Phase == BackfillPhase.CreditNotes
            ? state with { Phase = BackfillPhase.Invoices, Cursor = null }
            : state with { Phase = BackfillPhase.Done, Cursor = null };
    }
}
