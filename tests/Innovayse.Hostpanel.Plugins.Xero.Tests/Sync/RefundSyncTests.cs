using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.Xero.Sync;
using Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Sync;

/// <summary>The refund sync: a credit note and its cash refund, each refund with its own id, amount and date.</summary>
public sealed class RefundSyncTests
{
    /// <summary>The date of the first refund.</summary>
    private static readonly DateTimeOffset FirstRefundAt = PluginFixture.Now.AddDays(5);

    /// <summary>The date of the second refund.</summary>
    private static readonly DateTimeOffset SecondRefundAt = PluginFixture.Now.AddDays(9);

    /// <summary>
    /// A refund without a panel credit note gets a credit note keyed by its refund id, of its own amount and date, and the
    /// same amount is paid out; the keys carry no time and no amount.
    /// </summary>
    [Fact]
    public async Task Refund_CreatesACreditNoteAndAPayment_OfItsOwnAmountDateAndId()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync();
        fixture.Server.Enqueue(XeroReplies.NoCreditNotes);
        fixture.Server.Enqueue(XeroReplies.CreditNoteCreated);
        fixture.Server.Enqueue(XeroReplies.PaymentCreated);
        var refund = BillingSamples.Refund(7001, 10.00m, FirstRefundAt);

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.Refunded, BillingSamples.Invoice(version: 2, refunds: [refund]), refund: refund));

        var calls = fixture.Server.Requests.Skip(seeded).ToList();
        calls.Select(call => call.Method).Should().Equal("GET", "PUT", "PUT");
        Uri.UnescapeDataString(calls[0].PathAndQuery).Should().Contain("CreditNoteNumber==\"HP-1001-R7001\"");
        calls[1].PathAndQuery.Should().Be("/api.xro/2.0/CreditNotes?unitdp=4");
        calls[1].Header("Idempotency-Key").Should().Be(IdempotencyKeys.RefundCreditNote(PluginFixture.InvoiceId, 7001));
        calls[2].PathAndQuery.Should().Be("/api.xro/2.0/Payments");
        calls[2].Header("Idempotency-Key").Should().Be(IdempotencyKeys.RefundPayment(PluginFixture.InvoiceId, 7001));

        var note = calls[1].Json().GetProperty("CreditNotes")[0];
        note.GetProperty("Type").GetString().Should().Be("ACCRECCREDIT");
        note.GetProperty("CreditNoteNumber").GetString().Should().Be("HP-1001-R7001");
        note.GetProperty("LineAmountTypes").GetString().Should().Be("Inclusive");
        note.GetProperty("Date").GetString().Should().Be("2026-12-06");
        var line = note.GetProperty("LineItems")[0];
        line.GetProperty("Quantity").GetDecimal().Should().Be(1);
        line.GetProperty("UnitAmount").GetDecimal().Should().Be(10.00m);
        line.GetProperty("TaxType").GetString().Should().Be("OUTPUT2");
        line.GetProperty("TaxAmount").GetDecimal().Should().Be(1.67m);

        var payment = calls[2].Json().GetProperty("Payments")[0];
        payment.GetProperty("CreditNote").GetProperty("CreditNoteID").GetString().Should().Be(XeroReplies.CreditNoteId);
        payment.TryGetProperty("Invoice", out _).Should().BeFalse();
        payment.GetProperty("Amount").GetDecimal().Should().Be(10.00m);
        payment.GetProperty("Date").GetString().Should().Be("2026-12-06");
        payment.GetProperty("Account").GetProperty("Code").GetString().Should().Be("090");
    }

    /// <summary>A second partial refund is its own credit note and its own cash refund, of its own amount and date.</summary>
    [Fact]
    public async Task PartialRefunds_EachGetTheirOwnAmountDateAndId()
    {
        await using var fixture = await PluginFixture.StartAsync();
        await fixture.SeedInvoiceAsync();
        fixture.Server.Enqueue(XeroReplies.NoCreditNotes);
        fixture.Server.Enqueue(XeroReplies.CreditNoteCreated);
        fixture.Server.Enqueue(XeroReplies.PaymentCreated);
        var first = BillingSamples.Refund(7001, 10.00m, FirstRefundAt);
        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.Refunded, BillingSamples.Invoice(version: 2, refunds: [first]), refund: first));
        var before = fixture.Server.Requests.Count;
        fixture.Server.Enqueue(XeroReplies.NoCreditNotes);
        fixture.Server.Enqueue(XeroReplies.CreditNoteCreated);
        fixture.Server.Enqueue(XeroReplies.PaymentCreated);
        var second = BillingSamples.Refund(7002, 15.00m, SecondRefundAt);

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.Refunded, BillingSamples.Invoice(version: 3, refunds: [first, second]), refund: second));

        var calls = fixture.Server.Requests.Skip(before).ToList();
        calls.Select(call => call.Method).Should().Equal("GET", "PUT", "PUT");
        calls[1].Header("Idempotency-Key").Should().Be(IdempotencyKeys.RefundCreditNote(PluginFixture.InvoiceId, 7002));
        calls[1].Json().GetProperty("CreditNotes")[0].GetProperty("CreditNoteNumber").GetString().Should().Be("HP-1001-R7002");
        calls[1].Json().GetProperty("CreditNotes")[0].GetProperty("LineItems")[0].GetProperty("UnitAmount").GetDecimal().Should().Be(15.00m);
        var payment = calls[2].Json().GetProperty("Payments")[0];
        payment.GetProperty("Amount").GetDecimal().Should().Be(15.00m);
        payment.GetProperty("Date").GetString().Should().Be("2026-12-10");
        calls[2].Header("Idempotency-Key").Should().Be(IdempotencyKeys.RefundPayment(PluginFixture.InvoiceId, 7002));
    }

    /// <summary>A redelivered refund is recorded once and creates nothing more.</summary>
    [Fact]
    public async Task Refund_Redelivered_IsSyncedOnce()
    {
        await using var fixture = await PluginFixture.StartAsync();
        await fixture.SeedInvoiceAsync();
        fixture.Server.Enqueue(XeroReplies.NoCreditNotes);
        fixture.Server.Enqueue(XeroReplies.CreditNoteCreated);
        fixture.Server.Enqueue(XeroReplies.PaymentCreated);
        var refund = BillingSamples.Refund(7001, 10.00m, FirstRefundAt);
        var refunded = BillingSamples.Event(
            BillingDocumentEventKind.Refunded, BillingSamples.Invoice(version: 2, refunds: [refund]), refund: refund);
        await fixture.DeliverAsync(refunded);
        var before = fixture.Server.Requests.Count;

        await fixture.DeliverAsync(refunded);

        fixture.Server.Requests.Should().HaveCount(before);
    }

    /// <summary>The refund is split over the invoice lines in proportion to what they cost, each part with its own tax type and share of tax.</summary>
    [Fact]
    public async Task Refund_IsSplitOverTheLines_ByWhatTheyCost()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var invoice = BillingSamples.Invoice(lines: [BillingSamples.VatLine(1, 2, 20m), BillingSamples.Line(2, 1, 12m)]);
        var seeded = await fixture.SeedInvoiceAsync(invoice);
        fixture.Server.Enqueue(XeroReplies.NoCreditNotes);
        fixture.Server.Enqueue(XeroReplies.CreditNoteCreated);
        fixture.Server.Enqueue(XeroReplies.PaymentCreated);
        var refund = BillingSamples.Refund(7001, 30.00m, FirstRefundAt);

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.Refunded,
            BillingSamples.Invoice(version: 2, lines: invoice.Lines, refunds: [refund]),
            refund: refund));

        var lines = fixture.Server.Requests.Skip(seeded).ElementAt(1).Json().GetProperty("CreditNotes")[0].GetProperty("LineItems");
        lines.GetArrayLength().Should().Be(2);
        lines[0].GetProperty("UnitAmount").GetDecimal().Should().Be(24.00m);
        lines[0].GetProperty("TaxAmount").GetDecimal().Should().Be(4.00m);
        lines[0].GetProperty("TaxType").GetString().Should().Be("OUTPUT2");
        lines[1].GetProperty("UnitAmount").GetDecimal().Should().Be(6.00m);
        lines[1].GetProperty("TaxAmount").GetDecimal().Should().Be(0m);
        lines[1].GetProperty("TaxType").GetString().Should().Be("NONE");
    }

    /// <summary>
    /// A refund the panel issued a credit note for waits for that credit note, then is paid against it; no second credit
    /// note is made from the refund.
    /// </summary>
    [Fact]
    public async Task RefundWithAPanelCreditNote_WaitsForIt_ThenPaysAgainstIt()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync();
        var refund = BillingSamples.Refund(7001, 10.00m, FirstRefundAt, BillingSamples.CreditNoteId);
        var refunded = BillingSamples.Event(
            BillingDocumentEventKind.Refunded, BillingSamples.Invoice(version: 2, refunds: [refund]), refund: refund);

        var early = () => fixture.DeliverAsync(refunded);

        await early.Should().ThrowAsync<XeroSyncPendingException>();
        fixture.Server.Requests.Should().HaveCount(seeded, "nothing can be paid before the credit note is in Xero");
        (await fixture.InvoiceViewAsync()).GetProperty("lastError").GetString().Should().Be(SyncErrorCodes.CreditNotePending);

        fixture.Server.Enqueue(XeroReplies.NoCreditNotes);
        fixture.Server.Enqueue(XeroReplies.CreditNoteCreated);
        await fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.CreditNoteIssued, BillingSamples.CreditNote()));
        var beforePayment = fixture.Server.Requests.Count;
        fixture.Server.Enqueue(XeroReplies.PaymentCreated);

        await fixture.DeliverAsync(refunded);

        var calls = fixture.Server.Requests.Skip(beforePayment).ToList();
        calls.Should().ContainSingle();
        calls[0].PathAndQuery.Should().Be("/api.xro/2.0/Payments");
        var payment = calls[0].Json().GetProperty("Payments")[0];
        payment.GetProperty("CreditNote").GetProperty("CreditNoteID").GetString().Should().Be(XeroReplies.CreditNoteId);
        payment.GetProperty("Amount").GetDecimal().Should().Be(10.00m);
        fixture.Server.Requests.Count(call =>
            call.Method == "PUT" && call.PathAndQuery.StartsWith("/api.xro/2.0/CreditNotes", StringComparison.Ordinal)).Should().Be(1);
        (await fixture.InvoiceViewAsync()).GetProperty("state").GetString().Should().Be("synced");
    }

    /// <summary>A refund in another currency than its invoice is recorded as failed, posts nothing and is not retried.</summary>
    [Fact]
    public async Task Refund_InAnotherCurrency_IsFailedAndNotRetried()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync();
        var refund = BillingSamples.Refund(7001, 10.00m, FirstRefundAt) with { Currency = "EUR" };

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.Refunded, BillingSamples.Invoice(version: 2, refunds: [refund]), refund: refund));

        fixture.Server.Requests.Should().HaveCount(seeded);
        var view = await fixture.InvoiceViewAsync();
        view.GetProperty("state").GetString().Should().Be("failed");
        view.GetProperty("lastError").GetString().Should().Be(SyncErrorCodes.CurrencyMismatch);
    }
}
