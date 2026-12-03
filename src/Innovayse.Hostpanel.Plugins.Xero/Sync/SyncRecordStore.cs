using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Store;

namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>
/// Keeps the sync records, the contact of each client, the backfill checkpoint and the per-document claim in the
/// plugin-wide store.
/// </summary>
public sealed class SyncRecordStore
{
    /// <summary>How long a claim lives; longer than one sync attempt, so it outlives the call that holds it.</summary>
    public static readonly TimeSpan ClaimLifetime = TimeSpan.FromMinutes(3);

    /// <summary>The prefix of an invoice record key.</summary>
    private const string InvoicePrefix = "invoice:";

    /// <summary>The prefix of a credit note record key.</summary>
    private const string CreditNotePrefix = "creditnote:";

    /// <summary>The prefix of a contact key.</summary>
    private const string ContactPrefix = "contact:";

    /// <summary>The prefix of a claim key.</summary>
    private const string ClaimPrefix = "claim:";

    /// <summary>The key of the backfill checkpoint.</summary>
    private const string BackfillKey = "backfill";

    /// <summary>How records are written: enum names, so a stored record stays readable when a value is added.</summary>
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    /// <summary>The plugin-wide store.</summary>
    private readonly IPluginStore _store;

    /// <summary>Initializes the store.</summary>
    /// <param name="store">The plugin-wide store.</param>
    public SyncRecordStore(IPluginStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Reads the record of a document.</summary>
    /// <param name="kind">The document kind.</param>
    /// <param name="documentId">The panel document id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record, or <see langword="null"/> when none is stored or it cannot be read.</returns>
    public Task<SyncRecord?> GetAsync(BillingDocumentKind kind, int documentId, CancellationToken ct)
    {
        return ReadAsync<SyncRecord>(RecordKey(kind, documentId), ct);
    }

    /// <summary>Writes a record, replacing the earlier one.</summary>
    /// <param name="record">The record.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when written.</returns>
    public Task SaveAsync(SyncRecord record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        return WriteAsync(RecordKey(record.Kind, record.DocumentId), record, ct);
    }

    /// <summary>Reads the Xero contact of a client.</summary>
    /// <param name="clientId">The panel client id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The contact record, or <see langword="null"/>.</returns>
    public async Task<ContactRecord?> GetContactAsync(int clientId, CancellationToken ct)
    {
        var contact = await ReadAsync<ContactRecord>(ContactKey(clientId), ct);
        return contact is not null && Guid.TryParseExact(contact.ContactId, "D", out _) ? contact : null;
    }

    /// <summary>Writes the Xero contact of a client.</summary>
    /// <param name="clientId">The panel client id.</param>
    /// <param name="contact">The contact record.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when written.</returns>
    public Task SaveContactAsync(int clientId, ContactRecord contact, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(contact);
        return WriteAsync(ContactKey(clientId), contact, ct);
    }

    /// <summary>Reads the backfill checkpoint.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The checkpoint, or <see langword="null"/> when no backfill ever started.</returns>
    public Task<BackfillState?> GetBackfillAsync(CancellationToken ct)
    {
        return ReadAsync<BackfillState>(BackfillKey, ct);
    }

    /// <summary>Writes the backfill checkpoint.</summary>
    /// <param name="state">The checkpoint.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when written.</returns>
    public Task SaveBackfillAsync(BackfillState state, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(state);
        return WriteAsync(BackfillKey, state, ct);
    }

    /// <summary>
    /// Claims a document for one sync attempt. With the advanced store exactly one caller wins across processes; an older
    /// store has no atomic write, so the caller relies on its in-process lock and on the idempotency keys.
    /// </summary>
    /// <param name="kind">The document kind.</param>
    /// <param name="documentId">The panel document id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> when the caller holds the claim.</returns>
    public Task<bool> TryClaimAsync(BillingDocumentKind kind, int documentId, CancellationToken ct)
    {
        return _store is IPluginStoreAdvanced advanced
            ? advanced.SetIfAbsentAsync(ClaimKey(kind, documentId), "syncing", ClaimLifetime, ct)
            : Task.FromResult(true);
    }

    /// <summary>Releases a claim.</summary>
    /// <param name="kind">The document kind.</param>
    /// <param name="documentId">The panel document id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when released.</returns>
    public async Task ReleaseAsync(BillingDocumentKind kind, int documentId, CancellationToken ct)
    {
        if (_store is IPluginStoreAdvanced)
        {
            await _store.RemoveAsync(ClaimKey(kind, documentId), ct);
        }
    }

    /// <summary>Reads and parses a stored value.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="key">The key.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The value, or <see langword="null"/> when none is stored or it cannot be read.</returns>
    private async Task<T?> ReadAsync<T>(string key, CancellationToken ct)
        where T : class
    {
        var text = await _store.GetAsync(key, ct);
        if (text is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(text, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Serialises and stores a value.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when written.</returns>
    private Task WriteAsync<T>(string key, T value, CancellationToken ct)
    {
        return _store.SetAsync(key, JsonSerializer.Serialize(value, Json), ct);
    }

    /// <summary>Builds the key of a record.</summary>
    /// <param name="kind">The document kind.</param>
    /// <param name="documentId">The panel document id.</param>
    /// <returns>The key.</returns>
    private static string RecordKey(BillingDocumentKind kind, int documentId)
    {
        return (kind == BillingDocumentKind.Invoice ? InvoicePrefix : CreditNotePrefix)
            + documentId.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Builds the key of a contact.</summary>
    /// <param name="clientId">The panel client id.</param>
    /// <returns>The key.</returns>
    private static string ContactKey(int clientId)
    {
        return ContactPrefix + clientId.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Builds the key of a claim.</summary>
    /// <param name="kind">The document kind.</param>
    /// <param name="documentId">The panel document id.</param>
    /// <returns>The key.</returns>
    private static string ClaimKey(BillingDocumentKind kind, int documentId)
    {
        return ClaimPrefix + RecordKey(kind, documentId);
    }
}
