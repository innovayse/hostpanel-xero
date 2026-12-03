using System.Globalization;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.Xero.Settings;
using Innovayse.Hostpanel.Plugins.Xero.Vendor;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>
/// The one-way sync of billing documents (invoices and credit notes) to Xero. Every call hands over the whole document, and
/// the service brings Xero in line with it: the contact, the document, each payment and reversal, each refund. Each Xero
/// id is stored as soon as its step succeeds, so a retry resumes there. Before a create the plugin looks the document up
/// by its number, and every write carries an idempotency key built from panel ids, so a retry never makes a second
/// document. A document older than what was already written (<c>BillingDocument.Version</c>) is ignored. Panel data is
/// never changed.
/// </summary>
public sealed class InvoiceSyncService : IDisposable
{
    /// <summary>The records.</summary>
    private readonly SyncRecordStore _records;

    /// <summary>The Accounting API.</summary>
    private readonly XeroAccountingClient _xero;

    /// <summary>The account mapping.</summary>
    private readonly AccountMap _accounts;

    /// <summary>The tax mapping.</summary>
    private readonly TaxMap _taxes;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>The logger.</summary>
    private readonly ILogger _logger;

    /// <summary>Serialises sync attempts in this process.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Initializes the service.</summary>
    /// <param name="records">The records.</param>
    /// <param name="xero">The Accounting API.</param>
    /// <param name="accounts">The account mapping.</param>
    /// <param name="taxes">The tax mapping.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public InvoiceSyncService(
        SyncRecordStore records,
        XeroAccountingClient xero,
        AccountMap accounts,
        TaxMap taxes,
        TimeProvider timeProvider,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(xero);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(taxes);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _records = records;
        _xero = xero;
        _accounts = accounts;
        _taxes = taxes;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Routes one billing event to the sync of its document.</summary>
    /// <param name="billingEvent">The event.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The result, or <see langword="null"/> when the event is not one this plugin acts on (a kind it does not know, or a document of the wrong kind).</returns>
    public async Task<SyncResult?> HandleAsync(BillingDocumentEvent billingEvent, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(billingEvent);

        var route = Route(billingEvent);
        if (route is null)
        {
            _logger.LogInformation(
                "A billing event of kind {Kind} was ignored (key {Key}).", billingEvent.Kind, billingEvent.IdempotencyKey);
            return null;
        }

        return await ApplyAsync(billingEvent.Document, route.Payment, route.Refund, route.Voided, ct);
    }

    /// <summary>Brings Xero in line with a document read by a backfill.</summary>
    /// <param name="document">The document as it stands now.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The result.</returns>
    public Task<SyncResult> ApplyAsync(BillingDocument document, CancellationToken ct)
    {
        return ApplyAsync(document, null, null, false, ct);
    }

    /// <summary>Reads the record of a document.</summary>
    /// <param name="kind">The document kind.</param>
    /// <param name="documentId">The panel document id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record, or <see langword="null"/>.</returns>
    public Task<SyncRecord?> GetAsync(BillingDocumentKind kind, int documentId, CancellationToken ct)
    {
        return _records.GetAsync(kind, documentId, ct);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _gate.Dispose();
    }

    /// <summary>Decides what an event asks for.</summary>
    /// <param name="billingEvent">The event.</param>
    /// <returns>What to apply, or <see langword="null"/> when the event is ignored.</returns>
    private static Routed? Route(BillingDocumentEvent billingEvent)
    {
        BillingDocumentKind? expected = billingEvent.Kind switch
        {
            BillingDocumentEventKind.InvoiceIssued
                or BillingDocumentEventKind.InvoiceUpdated
                or BillingDocumentEventKind.InvoicePaid
                or BillingDocumentEventKind.InvoiceVoided
                or BillingDocumentEventKind.PaymentRecorded
                or BillingDocumentEventKind.PaymentReversed
                or BillingDocumentEventKind.Refunded => BillingDocumentKind.Invoice,
            BillingDocumentEventKind.CreditNoteIssued or BillingDocumentEventKind.CreditNoteVoided => BillingDocumentKind.CreditNote,
            _ => null,
        };
        if (expected is null || expected != billingEvent.Document.Kind)
        {
            return null;
        }

        return new Routed(
            billingEvent.Kind is BillingDocumentEventKind.InvoiceVoided or BillingDocumentEventKind.CreditNoteVoided,
            billingEvent.Kind is BillingDocumentEventKind.PaymentRecorded or BillingDocumentEventKind.PaymentReversed
                ? billingEvent.Payment
                : null,
            billingEvent.Kind == BillingDocumentEventKind.Refunded ? billingEvent.Refund : null);
    }

    /// <summary>Replaces an entry of a record by the one with the same id.</summary>
    /// <param name="record">The record.</param>
    /// <param name="entry">The changed entry.</param>
    /// <returns>The record.</returns>
    private static SyncRecord Replace(SyncRecord record, PaymentEntry entry)
    {
        return record with { Payments = [.. record.Payments.Select(item => item.PaymentId == entry.PaymentId ? entry : item)] };
    }

    /// <summary>Replaces a refund of a record by the one with the same id.</summary>
    /// <param name="record">The record.</param>
    /// <param name="refund">The changed refund.</param>
    /// <returns>The record.</returns>
    private static SyncRecord Replace(SyncRecord record, RefundEntry refund)
    {
        return record with { Refunds = [.. record.Refunds.Select(item => item.RefundId == refund.RefundId ? refund : item)] };
    }

    /// <summary>The payments of a document, plus the one an event carries when the document does not list it.</summary>
    /// <param name="document">The document.</param>
    /// <param name="extra">The payment of the event, or <see langword="null"/>.</param>
    /// <returns>The payments, oldest first.</returns>
    private static List<BillingPayment> PaymentsOf(BillingDocument document, BillingPayment? extra)
    {
        List<BillingPayment> payments = [.. document.Payments];
        if (extra is not null && payments.TrueForAll(payment => payment.PaymentId != extra.PaymentId))
        {
            payments.Add(extra);
        }

        return payments;
    }

    /// <summary>The refunds of a document, plus the one an event carries when the document does not list it.</summary>
    /// <param name="document">The document.</param>
    /// <param name="extra">The refund of the event, or <see langword="null"/>.</param>
    /// <returns>The refunds, oldest first.</returns>
    private static List<BillingRefund> RefundsOf(BillingDocument document, BillingRefund? extra)
    {
        List<BillingRefund> refunds = [.. document.Refunds];
        if (extra is not null && refunds.TrueForAll(refund => refund.RefundId != extra.RefundId))
        {
            refunds.Add(extra);
        }

        return refunds;
    }

    /// <summary>Whether two currency codes are the same.</summary>
    /// <param name="left">One code.</param>
    /// <param name="right">The other code.</param>
    /// <returns><see langword="true"/> when they match, ignoring case.</returns>
    private static bool SameCurrency(string left, string right)
    {
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Applies a document under the in-process lock.</summary>
    /// <param name="document">The document.</param>
    /// <param name="payment">The payment of the event, or <see langword="null"/>.</param>
    /// <param name="refund">The refund of the event, or <see langword="null"/>.</param>
    /// <param name="voidRequested">Whether the event is a voiding, whatever the status of the document says.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The result.</returns>
    private async Task<SyncResult> ApplyAsync(
        BillingDocument document, BillingPayment? payment, BillingRefund? refund, bool voidRequested, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);

        await _gate.WaitAsync(ct);
        try
        {
            var existing = await _records.GetAsync(document.Kind, document.DocumentId, ct);
            if (existing is not null && document.Version < existing.WrittenVersion)
            {
                _logger.LogInformation(
                    "{Kind} {DocumentId} version {Version} is older than the written {Written} and was skipped.",
                    document.Kind,
                    document.DocumentId,
                    document.Version,
                    existing.WrittenVersion);
                return new SyncResult(existing, true);
            }

            var voided = document.Status == BillingDocumentStatus.Voided || voidRequested;
            var payments = PaymentsOf(document, payment);
            var refunds = RefundsOf(document, refund);
            var record = Plan(existing, document, payments, refunds);
            if (existing is { State: SyncState.Synced } && document.Version == existing.WrittenVersion && record.IsComplete(voided))
            {
                return new SyncResult(existing, false);
            }

            record = record with { State = SyncState.Queued };
            await _records.SaveAsync(record, ct);
            return new SyncResult(await RunAsync(record, document, payments, refunds, voided, ct), false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Opens the record of a document, or adds the entries of payments and refunds the record does not hold yet.</summary>
    /// <param name="existing">The stored record, or <see langword="null"/>.</param>
    /// <param name="document">The document.</param>
    /// <param name="payments">Its payments.</param>
    /// <param name="refunds">Its refunds.</param>
    /// <returns>The record.</returns>
    private SyncRecord Plan(
        SyncRecord? existing, BillingDocument document, List<BillingPayment> payments, List<BillingRefund> refunds)
    {
        var record = existing ?? new SyncRecord(
            document.Kind,
            document.DocumentId,
            document.Client.ClientId,
            document.Currency.ToUpperInvariant(),
            0,
            null,
            null,
            false,
            [],
            [],
            SyncState.Queued,
            0,
            null,
            _timeProvider.GetUtcNow());
        var paymentEntries = record.Payments.ToList();
        paymentEntries.AddRange(payments
            .Where(payment => paymentEntries.TrueForAll(entry => entry.PaymentId != payment.PaymentId))
            .Select(payment => new PaymentEntry(payment.PaymentId, payment.IsReversal, payment.Amount, null, null, false, false))
            .ToList());
        var refundEntries = record.Refunds.ToList();
        refundEntries.AddRange(refunds
            .Where(refund => refundEntries.TrueForAll(entry => entry.RefundId != refund.RefundId))
            .Select(refund => new RefundEntry(refund.RefundId, refund.Amount, refund.RefundedAt, refund.CreditNoteId, null, false))
            .ToList());
        return record with { Payments = paymentEntries, Refunds = refundEntries };
    }

    /// <summary>Runs every missing step of a record under the cross-process claim.</summary>
    /// <param name="record">The stored record.</param>
    /// <param name="document">The document.</param>
    /// <param name="payments">Its payments.</param>
    /// <param name="refunds">Its refunds.</param>
    /// <param name="voided">Whether the document is voided.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record after the attempt.</returns>
    private async Task<SyncRecord> RunAsync(
        SyncRecord record,
        BillingDocument document,
        List<BillingPayment> payments,
        List<BillingRefund> refunds,
        bool voided,
        CancellationToken ct)
    {
        if (!await _records.TryClaimAsync(record.Kind, record.DocumentId, ct))
        {
            // Another process is syncing this document right now; the record stays queued.
            return record;
        }

        try
        {
            record = record with { Attempts = record.Attempts + 1, UpdatedAt = _timeProvider.GetUtcNow() };
            var accounts = _accounts.Find(document.Currency);
            if (accounts is null && !voided)
            {
                return await FailAsync(record, SyncErrorCodes.CurrencyNotMapped, document.Currency.ToUpperInvariant(), ct);
            }

            if (!voided
                && (payments.Exists(payment => !SameCurrency(payment.Currency, document.Currency))
                    || refunds.Exists(refund => !SameCurrency(refund.Currency, document.Currency))))
            {
                return await FailAsync(record, SyncErrorCodes.CurrencyMismatch, document.Currency.ToUpperInvariant(), ct);
            }

            try
            {
                // Mapped before anything is sent, so a tax the operator has not mapped posts nothing at all.
                var lines = voided ? null : DocumentBuilder.Lines(document, accounts!, _taxes);
                record = await RunStepsAsync(record, document, payments, accounts, lines, voided, ct);
            }
            catch (TaxNotMappedException exception)
            {
                return await FailAsync(record, SyncErrorCodes.TaxNotMapped, AccountingReplyReader.Shorten(exception.Message), ct);
            }
            catch (SyncHaltException halt)
            {
                var stored = await _records.GetAsync(record.Kind, record.DocumentId, ct) ?? record;
                stored = stored with { Attempts = record.Attempts };
                return halt.Code == SyncErrorCodes.CreditNotePending
                    ? await QueueAsync(stored, halt.Code, ct)
                    : await FailAsync(stored, halt.Code, halt.Detail, ct);
            }
            catch (XeroApiException exception)
            {
                _logger.LogWarning(
                    "The Xero sync of {Kind} {DocumentId} stopped ({Fault}).", record.Kind, record.DocumentId, exception.Fault);
                var stored = await _records.GetAsync(record.Kind, record.DocumentId, ct) ?? record;
                stored = stored with { Attempts = record.Attempts };
                return exception.Fault switch
                {
                    XeroFault.NotConnected => await FailAsync(stored, SyncErrorCodes.NotConnected, null, ct),
                    XeroFault.Rejected => await FailAsync(stored, SyncErrorCodes.VendorRejected, exception.VendorMessage, ct),
                    _ => await QueueAsync(stored, SyncErrorCodes.VendorUnavailable, ct),
                };
            }

            var unmatched = record.Payments.FirstOrDefault(payment => payment.Unmatched);
            record = unmatched is null
                ? record with { State = SyncState.Synced, LastError = null, UpdatedAt = _timeProvider.GetUtcNow() }
                : record with
                {
                    State = SyncState.Failed,
                    LastError = new SyncError(
                        SyncErrorCodes.ReversalUnmatched,
                        string.Create(CultureInfo.InvariantCulture, $"payment entry {unmatched.PaymentId}"),
                        _timeProvider.GetUtcNow()),
                    UpdatedAt = _timeProvider.GetUtcNow(),
                };
            await _records.SaveAsync(record, ct);
            _logger.LogInformation("{Kind} {DocumentId} is in step with Xero ({State}).", record.Kind, record.DocumentId, record.State);
            return record;
        }
        finally
        {
            await _records.ReleaseAsync(record.Kind, record.DocumentId, CancellationToken.None);
        }
    }

    /// <summary>Runs the missing steps, saving the record after each one.</summary>
    /// <param name="record">The record.</param>
    /// <param name="document">The document.</param>
    /// <param name="payments">Its payments.</param>
    /// <param name="accounts">The accounts of its currency; <see langword="null"/> only for a voided document.</param>
    /// <param name="lines">The mapped lines; <see langword="null"/> only for a voided document.</param>
    /// <param name="voided">Whether the document is voided.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record with every step done.</returns>
    /// <exception cref="XeroApiException">Thrown when a step fails; the steps before it stay stored.</exception>
    /// <exception cref="SyncHaltException">Thrown when a step cannot go on until something else changes.</exception>
    private async Task<SyncRecord> RunStepsAsync(
        SyncRecord record,
        BillingDocument document,
        List<BillingPayment> payments,
        CurrencyAccounts? accounts,
        IReadOnlyList<LineDraft>? lines,
        bool voided,
        CancellationToken ct)
    {
        if (voided)
        {
            return await VoidAsync(record, document, ct);
        }

        var contactId = await EnsureContactAsync(document, ct);
        return document.Kind == BillingDocumentKind.Invoice
            ? await SyncInvoiceAsync(record, document, payments, accounts!, lines!, contactId, ct)
            : await SyncCreditNoteAsync(record, document, lines!, contactId, ct);
    }

    /// <summary>Voids the document in Xero, when Xero holds it.</summary>
    /// <param name="record">The record.</param>
    /// <param name="document">The document.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record with the voiding done.</returns>
    /// <exception cref="XeroApiException">Thrown when a call fails.</exception>
    private async Task<SyncRecord> VoidAsync(SyncRecord record, BillingDocument document, CancellationToken ct)
    {
        var isInvoice = document.Kind == BillingDocumentKind.Invoice;
        var xeroId = record.XeroId
            ?? (isInvoice
                ? await _xero.FindInvoiceAsync(IdempotencyKeys.InvoiceNumber(document.DocumentId), ct)
                : await _xero.FindCreditNoteAsync(IdempotencyKeys.CreditNoteNumber(document.DocumentId), ct));
        if (xeroId is not null && isInvoice)
        {
            await _xero.VoidInvoiceAsync(xeroId, IdempotencyKeys.InvoiceVoid(document.DocumentId), ct);
        }
        else if (xeroId is not null)
        {
            await _xero.VoidCreditNoteAsync(xeroId, IdempotencyKeys.CreditNoteVoid(document.DocumentId), ct);
        }

        // A document Xero never held needs nothing: it is not created just to be voided.
        record = record with { XeroId = xeroId, VoidDone = true, WrittenVersion = document.Version };
        await _records.SaveAsync(record, ct);
        return record;
    }

    /// <summary>Writes the invoice, its payments and its refunds.</summary>
    /// <param name="record">The record.</param>
    /// <param name="document">The invoice.</param>
    /// <param name="payments">Its payments.</param>
    /// <param name="accounts">The accounts of its currency.</param>
    /// <param name="lines">Its mapped lines.</param>
    /// <param name="contactId">The Xero contact.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record with every step done.</returns>
    /// <exception cref="XeroApiException">Thrown when a call fails.</exception>
    /// <exception cref="SyncHaltException">Thrown when a step cannot go on.</exception>
    private async Task<SyncRecord> SyncInvoiceAsync(
        SyncRecord record,
        BillingDocument document,
        List<BillingPayment> payments,
        CurrencyAccounts accounts,
        IReadOnlyList<LineDraft> lines,
        string contactId,
        CancellationToken ct)
    {
        var draft = DocumentBuilder.Invoice(document, contactId, lines);
        var hash = DocumentBuilder.Fingerprint(draft);
        if (record.XeroId is null)
        {
            if (await _xero.FindInvoiceAsync(draft.Number, ct) is { } found)
            {
                // An earlier attempt created it and the answer was lost; it is brought to this content just below.
                record = record with { XeroId = found };
            }
            else
            {
                var created = await _xero.CreateInvoiceAsync(draft, IdempotencyKeys.Invoice(document.DocumentId), ct);
                record = record with { XeroId = created, ContentHash = hash };
            }

            await _records.SaveAsync(record, ct);
        }

        if (!string.Equals(record.ContentHash, hash, StringComparison.Ordinal))
        {
            // An event that changes nothing on the invoice (a payment) writes no invoice, which Xero may refuse once it is paid.
            await _xero.UpdateInvoiceAsync(
                record.XeroId!, draft, IdempotencyKeys.InvoiceUpdate(document.DocumentId, document.Version), ct);
            record = record with { ContentHash = hash };
            await _records.SaveAsync(record, ct);
        }

        if (document.Version > record.WrittenVersion)
        {
            record = record with { WrittenVersion = document.Version };
            await _records.SaveAsync(record, ct);
        }

        record = await PostPaymentsAsync(record, document, payments, accounts, ct);
        return await PostRefundsAsync(record, document, accounts, lines, contactId, ct);
    }

    /// <summary>Writes the credit note of a panel credit note. Xero credit notes are written once.</summary>
    /// <param name="record">The record.</param>
    /// <param name="document">The credit note.</param>
    /// <param name="lines">Its mapped lines.</param>
    /// <param name="contactId">The Xero contact.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record with the credit note created.</returns>
    /// <exception cref="XeroApiException">Thrown when a call fails.</exception>
    private async Task<SyncRecord> SyncCreditNoteAsync(
        SyncRecord record, BillingDocument document, IReadOnlyList<LineDraft> lines, string contactId, CancellationToken ct)
    {
        if (record.XeroId is not null)
        {
            if (document.Version > record.WrittenVersion)
            {
                record = record with { WrittenVersion = document.Version };
                await _records.SaveAsync(record, ct);
            }

            return record;
        }

        var draft = DocumentBuilder.CreditNote(document, contactId, lines);
        var xeroId = await _xero.FindCreditNoteAsync(draft.Number, ct)
            ?? await _xero.CreateCreditNoteAsync(draft, IdempotencyKeys.CreditNote(document.DocumentId), ct);
        record = record with { XeroId = xeroId, WrittenVersion = document.Version };
        await _records.SaveAsync(record, ct);
        return record;
    }

    /// <summary>
    /// Records each payment of the invoice with its own amount and date, and takes back each reversal. Xero names no
    /// original on a reversal, so it is matched to the one recorded payment of the same amount; with none or several it
    /// is marked unmatched and left to the administrator, never guessed.
    /// </summary>
    /// <param name="record">The record.</param>
    /// <param name="document">The invoice.</param>
    /// <param name="payments">Its payments, oldest first.</param>
    /// <param name="accounts">The accounts of its currency.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record with every payment done.</returns>
    /// <exception cref="XeroApiException">Thrown when a call fails.</exception>
    private async Task<SyncRecord> PostPaymentsAsync(
        SyncRecord record, BillingDocument document, List<BillingPayment> payments, CurrencyAccounts accounts, CancellationToken ct)
    {
        foreach (var payment in payments)
        {
            var entry = record.Payments.First(item => item.PaymentId == payment.PaymentId);
            if (entry.Done)
            {
                continue;
            }

            if (!payment.IsReversal)
            {
                var xeroPaymentId = await _xero.CreatePaymentAsync(
                    new PaymentDraft(
                        record.XeroId!,
                        false,
                        accounts.BankAccountCode,
                        DocumentBuilder.DateOf(payment.ReceivedAt),
                        payment.Amount,
                        DocumentBuilder.Reference(document)),
                    IdempotencyKeys.Payment(document.DocumentId, payment.PaymentId),
                    ct);
                record = Replace(record, entry with { XeroPaymentId = xeroPaymentId, Done = true });
            }
            else
            {
                var candidates = record.Payments
                    .Where(item => !item.IsReversal && item.Done && item.XeroPaymentId is not null && item.ReversedBy is null
                        && item.Amount == payment.Amount)
                    .ToList();
                if (candidates.Count == 1)
                {
                    await _xero.DeletePaymentAsync(
                        candidates[0].XeroPaymentId!, IdempotencyKeys.PaymentReversal(document.DocumentId, payment.PaymentId), ct);
                    record = Replace(Replace(record, candidates[0] with { ReversedBy = payment.PaymentId }), entry with { Done = true });
                }
                else
                {
                    _logger.LogWarning(
                        "Reversal {PaymentId} of invoice {DocumentId} matches {Count} payments and was left to the administrator.",
                        payment.PaymentId,
                        document.DocumentId,
                        candidates.Count);
                    record = Replace(record, entry with { Done = true, Unmatched = true });
                }
            }

            await _records.SaveAsync(record, ct);
        }

        return record;
    }

    /// <summary>
    /// Pays out each refund with its own amount and date. A refund the panel issued a credit note for is paid against that
    /// credit note once it is in Xero; any other refund first gets a credit note of its own, keyed by its refund id.
    /// </summary>
    /// <param name="record">The record.</param>
    /// <param name="document">The invoice.</param>
    /// <param name="accounts">The accounts of its currency.</param>
    /// <param name="lines">The mapped lines of the invoice.</param>
    /// <param name="contactId">The Xero contact.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record with every refund done.</returns>
    /// <exception cref="XeroApiException">Thrown when a call fails.</exception>
    /// <exception cref="SyncHaltException">Thrown when a refund cannot be paid yet.</exception>
    private async Task<SyncRecord> PostRefundsAsync(
        SyncRecord record,
        BillingDocument document,
        CurrencyAccounts accounts,
        IReadOnlyList<LineDraft> lines,
        string contactId,
        CancellationToken ct)
    {
        foreach (var pending in record.Refunds.Where(refund => !refund.PaymentDone).ToList())
        {
            var refund = pending;
            if (refund.XeroCreditNoteId is null)
            {
                refund = refund.HostCreditNoteId is { } hostCreditNoteId
                    ? await ResolveHostCreditNoteAsync(refund, hostCreditNoteId, ct)
                    : await CreateRefundCreditNoteAsync(document, refund, lines, contactId, ct);
                record = Replace(record, refund);
                await _records.SaveAsync(record, ct);
            }

            await _xero.CreatePaymentAsync(
                new PaymentDraft(
                    refund.XeroCreditNoteId!,
                    true,
                    accounts.BankAccountCode,
                    DocumentBuilder.DateOf(refund.RefundedAt),
                    refund.Amount,
                    DocumentBuilder.Reference(document)),
                IdempotencyKeys.RefundPayment(document.DocumentId, refund.RefundId),
                ct);
            record = Replace(record, refund with { PaymentDone = true });
            await _records.SaveAsync(record, ct);
        }

        return record;
    }

    /// <summary>Finds the Xero credit note of a panel credit note a refund was issued against.</summary>
    /// <param name="refund">The refund.</param>
    /// <param name="hostCreditNoteId">The panel credit note id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The refund with its Xero credit note.</returns>
    /// <exception cref="SyncHaltException">Thrown when the credit note is not in Xero yet; its own events create it.</exception>
    private async Task<RefundEntry> ResolveHostCreditNoteAsync(RefundEntry refund, int hostCreditNoteId, CancellationToken ct)
    {
        var creditNote = await _records.GetAsync(BillingDocumentKind.CreditNote, hostCreditNoteId, ct);
        return creditNote?.XeroId is { } xeroId
            ? refund with { XeroCreditNoteId = xeroId }
            : throw new SyncHaltException(
                SyncErrorCodes.CreditNotePending,
                string.Create(CultureInfo.InvariantCulture, $"credit note {hostCreditNoteId}"));
    }

    /// <summary>Creates the credit note of a refund the panel issued none for.</summary>
    /// <param name="document">The invoice.</param>
    /// <param name="refund">The refund.</param>
    /// <param name="lines">The mapped lines of the invoice.</param>
    /// <param name="contactId">The Xero contact.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The refund with its Xero credit note.</returns>
    /// <exception cref="XeroApiException">Thrown when a call fails.</exception>
    /// <exception cref="SyncHaltException">Thrown when the invoice has nothing to split the refund over.</exception>
    private async Task<RefundEntry> CreateRefundCreditNoteAsync(
        BillingDocument document, RefundEntry refund, IReadOnlyList<LineDraft> lines, string contactId, CancellationToken ct)
    {
        var draft = DocumentBuilder.RefundCreditNote(document, refund, contactId, lines)
            ?? throw new SyncHaltException(
                SyncErrorCodes.RefundNotAllocatable,
                string.Create(CultureInfo.InvariantCulture, $"refund {refund.RefundId}"));
        var xeroId = await _xero.FindCreditNoteAsync(draft.Number, ct)
            ?? await _xero.CreateCreditNoteAsync(draft, IdempotencyKeys.RefundCreditNote(document.DocumentId, refund.RefundId), ct);
        return refund with { XeroCreditNoteId = xeroId };
    }

    /// <summary>Finds or creates the contact of the client, and brings it in line with what the panel shares.</summary>
    /// <param name="document">The document the client is read from.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The <c>ContactID</c>.</returns>
    /// <exception cref="XeroApiException">Thrown when a call fails.</exception>
    private async Task<string> EnsureContactAsync(BillingDocument document, CancellationToken ct)
    {
        var clientId = document.Client.ClientId;
        var draft = DocumentBuilder.Contact(document.Client);
        var fingerprint = DocumentBuilder.Fingerprint(draft);
        var known = await _records.GetContactAsync(clientId, ct);
        if (known is null)
        {
            known = await _xero.FindContactAsync(draft.ContactNumber, ct) is { } found
                ? new ContactRecord(found, null)
                : new ContactRecord(await _xero.CreateContactAsync(draft, IdempotencyKeys.Contact(clientId), ct), fingerprint);
            await _records.SaveContactAsync(clientId, known, ct);
        }

        if (!string.Equals(known.Fingerprint, fingerprint, StringComparison.Ordinal))
        {
            var code = string.Create(
                CultureInfo.InvariantCulture,
                $"{(document.Kind == BillingDocumentKind.Invoice ? 'i' : 'c')}{document.DocumentId}");
            await _xero.UpdateContactAsync(
                known.ContactId, draft, IdempotencyKeys.ContactUpdate(clientId, code, document.Version), ct);
            known = known with { Fingerprint = fingerprint };
            await _records.SaveContactAsync(clientId, known, ct);
        }

        return known.ContactId;
    }

    /// <summary>Stores a record as failed with an error the operator must act on.</summary>
    /// <param name="record">The record.</param>
    /// <param name="code">The error code.</param>
    /// <param name="detail">The reason in short, or <see langword="null"/>.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The stored record.</returns>
    private async Task<SyncRecord> FailAsync(SyncRecord record, string code, string? detail, CancellationToken ct)
    {
        var now = _timeProvider.GetUtcNow();
        record = record with { State = SyncState.Failed, LastError = new SyncError(code, detail, now), UpdatedAt = now };
        await _records.SaveAsync(record, ct);
        _logger.LogWarning("The Xero sync of {Kind} {DocumentId} failed ({Code}).", record.Kind, record.DocumentId, code);
        return record;
    }

    /// <summary>Stores a record as queued after a transient error.</summary>
    /// <param name="record">The record.</param>
    /// <param name="code">The error code.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The stored record.</returns>
    private async Task<SyncRecord> QueueAsync(SyncRecord record, string code, CancellationToken ct)
    {
        var now = _timeProvider.GetUtcNow();
        record = record with { State = SyncState.Queued, LastError = new SyncError(code, null, now), UpdatedAt = now };
        await _records.SaveAsync(record, ct);
        return record;
    }

    /// <summary>What an event asks for.</summary>
    /// <param name="Voided">Whether the event voids the document.</param>
    /// <param name="Payment">The payment the event carries, or <see langword="null"/>.</param>
    /// <param name="Refund">The refund the event carries, or <see langword="null"/>.</param>
    private sealed record Routed(bool Voided, BillingPayment? Payment, BillingRefund? Refund);

    /// <summary>Stops a sync that cannot go on until something else changes.</summary>
    private sealed class SyncHaltException : Exception
    {
        /// <summary>Initializes the exception.</summary>
        /// <param name="code">The error code to store.</param>
        /// <param name="detail">The reason in short.</param>
        public SyncHaltException(string code, string? detail)
            : base(code)
        {
            Code = code;
            Detail = detail;
        }

        /// <summary>Gets the error code to store.</summary>
        public string Code { get; }

        /// <summary>Gets the reason in short.</summary>
        public string? Detail { get; }
    }
}
