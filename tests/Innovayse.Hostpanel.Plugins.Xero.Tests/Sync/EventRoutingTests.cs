using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.Xero.Sync;
using Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Sync;

/// <summary>What each kind of billing event does in Xero.</summary>
public sealed class EventRoutingTests
{
    /// <summary>A newly issued invoice creates the contact and the invoice, and posts no payment.</summary>
    [Fact]
    public async Task InvoiceIssued_CreatesTheInvoice()
    {
        await using var fixture = await PluginFixture.StartAsync();

        await fixture.SeedInvoiceAsync();

        fixture.Server.Requests.Select(call => call.PathAndQuery).Should().NotContain("/api.xro/2.0/Payments");
        fixture.Server.Requests.Count(call => call.Method == "PUT").Should().Be(2);
    }

    /// <summary>A changed invoice is written over the one in Xero.</summary>
    [Fact]
    public async Task InvoiceUpdated_WritesTheInvoiceOverTheOneInXero()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync();
        fixture.Server.Enqueue(XeroReplies.Updated);

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.InvoiceUpdated, BillingSamples.Invoice(version: 2, lines: [BillingSamples.VatLine(1, 5, 20m)])));

        var call = fixture.Server.Requests.Skip(seeded).Single();
        call.Method.Should().Be("POST");
        call.PathAndQuery.Should().StartWith("/api.xro/2.0/Invoices/");
    }

    /// <summary>An invoice paid in full records its payments.</summary>
    [Fact]
    public async Task InvoicePaid_RecordsThePayment()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync();
        fixture.Server.Enqueue(XeroReplies.PaymentCreated);
        var payment = BillingSamples.Payment(9001, 48m, PluginFixture.Now.AddDays(1));

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.InvoicePaid,
            BillingSamples.Invoice(version: 2, status: BillingDocumentStatus.Settled, payments: [payment]),
            payment));

        fixture.Server.Requests.Skip(seeded).Single().PathAndQuery.Should().Be("/api.xro/2.0/Payments");
    }

    /// <summary>A payment recorded on an open invoice is posted with its own amount, even when the document does not list it.</summary>
    [Fact]
    public async Task PaymentRecorded_PostsThePaymentOfTheEvent()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync();
        fixture.Server.Enqueue(XeroReplies.PaymentCreated);
        var payment = BillingSamples.Payment(9001, 10m, PluginFixture.Now.AddDays(1));

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.PaymentRecorded, BillingSamples.Invoice(version: 2), payment));

        var call = fixture.Server.Requests.Skip(seeded).Single();
        call.Json().GetProperty("Payments")[0].GetProperty("Amount").GetDecimal().Should().Be(10m);
    }

    /// <summary>A reversal deletes the one payment of its amount in Xero.</summary>
    [Fact]
    public async Task PaymentReversed_DeletesTheMatchingPayment()
    {
        await using var fixture = await PluginFixture.StartAsync();
        await fixture.SeedInvoiceAsync();
        fixture.Server.Enqueue(XeroReplies.PaymentCreated);
        var payment = BillingSamples.Payment(9001, 48m, PluginFixture.Now.AddDays(1));
        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.PaymentRecorded, BillingSamples.Invoice(version: 2, payments: [payment]), payment));
        var before = fixture.Server.Requests.Count;
        fixture.Server.Enqueue(XeroReplies.Updated);
        var reversal = BillingSamples.Payment(9002, 48m, PluginFixture.Now.AddDays(2), isReversal: true);

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.PaymentReversed, BillingSamples.Invoice(version: 3, payments: [payment, reversal]), reversal));

        var call = fixture.Server.Requests.Skip(before).Single();
        call.Method.Should().Be("POST");
        call.PathAndQuery.Should().Be($"/api.xro/2.0/Payments/{XeroReplies.PaymentId}");
        call.Json().GetProperty("Status").GetString().Should().Be("DELETED");
        call.Header("Idempotency-Key").Should().Be(IdempotencyKeys.PaymentReversal(PluginFixture.InvoiceId, 9002));
    }

    /// <summary>A voided invoice is voided in Xero.</summary>
    [Fact]
    public async Task InvoiceVoided_VoidsTheInvoice()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync();
        fixture.Server.Enqueue(XeroReplies.Updated);

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.InvoiceVoided, BillingSamples.Invoice(version: 2, status: BillingDocumentStatus.Voided)));

        var call = fixture.Server.Requests.Skip(seeded).Single();
        call.PathAndQuery.Should().Be($"/api.xro/2.0/Invoices/{XeroReplies.InvoiceId}");
        call.Json().GetProperty("Invoices")[0].GetProperty("Status").GetString().Should().Be("VOIDED");
        call.Header("Idempotency-Key").Should().Be(IdempotencyKeys.InvoiceVoid(PluginFixture.InvoiceId));
    }

    /// <summary>An invoice voided before Xero ever held it is not created just to be voided.</summary>
    [Fact]
    public async Task InvoiceVoided_BeforeItWasPosted_CreatesNothing()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.Server.Enqueue(XeroReplies.NoInvoices);

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.InvoiceVoided, BillingSamples.Invoice(version: 2, status: BillingDocumentStatus.Voided)));

        fixture.Server.Requests.Should().ContainSingle().Which.Method.Should().Be("GET");
        (await fixture.InvoiceViewAsync()).GetProperty("state").GetString().Should().Be("synced");
    }

    /// <summary>A credit note issued by the panel becomes a credit note in Xero with its own lines.</summary>
    [Fact]
    public async Task CreditNoteIssued_CreatesTheCreditNote()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.Server.Enqueue(XeroReplies.NoContacts);
        fixture.Server.Enqueue(XeroReplies.ContactCreated);
        fixture.Server.Enqueue(XeroReplies.NoCreditNotes);
        fixture.Server.Enqueue(XeroReplies.CreditNoteCreated);

        await fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.CreditNoteIssued, BillingSamples.CreditNote()));

        var create = fixture.Server.Requests[^1];
        create.PathAndQuery.Should().Be("/api.xro/2.0/CreditNotes?unitdp=4");
        create.Header("Idempotency-Key").Should().Be(IdempotencyKeys.CreditNote(BillingSamples.CreditNoteId));
        var sent = create.Json().GetProperty("CreditNotes")[0];
        sent.GetProperty("Type").GetString().Should().Be("ACCRECCREDIT");
        sent.GetProperty("CreditNoteNumber").GetString().Should().Be("HP-CN2001");
        sent.GetProperty("Reference").GetString().Should().Be("CN-2026-2001");
        var line = sent.GetProperty("LineItems")[0];
        line.GetProperty("UnitAmount").GetDecimal().Should().Be(10m);
        line.GetProperty("TaxType").GetString().Should().Be("OUTPUT2");
        line.GetProperty("TaxAmount").GetDecimal().Should().Be(2m);
    }

    /// <summary>A voided credit note is voided in Xero.</summary>
    [Fact]
    public async Task CreditNoteVoided_VoidsTheCreditNote()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.Server.Enqueue(XeroReplies.NoContacts);
        fixture.Server.Enqueue(XeroReplies.ContactCreated);
        fixture.Server.Enqueue(XeroReplies.NoCreditNotes);
        fixture.Server.Enqueue(XeroReplies.CreditNoteCreated);
        await fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.CreditNoteIssued, BillingSamples.CreditNote()));
        var before = fixture.Server.Requests.Count;
        fixture.Server.Enqueue(XeroReplies.Updated);

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.CreditNoteVoided, BillingSamples.CreditNote(version: 2, status: BillingDocumentStatus.Voided)));

        var call = fixture.Server.Requests.Skip(before).Single();
        call.PathAndQuery.Should().Be($"/api.xro/2.0/CreditNotes/{XeroReplies.CreditNoteId}");
        call.Json().GetProperty("CreditNotes")[0].GetProperty("Status").GetString().Should().Be("VOIDED");
    }

    /// <summary>An event whose document is of the other kind, or whose kind is unknown, is acknowledged and does nothing.</summary>
    /// <param name="kind">The event kind.</param>
    /// <param name="documentIsInvoice">Whether the document of the event is an invoice.</param>
    [Theory]
    [InlineData(BillingDocumentEventKind.InvoiceIssued, false)]
    [InlineData(BillingDocumentEventKind.Refunded, false)]
    [InlineData(BillingDocumentEventKind.CreditNoteIssued, true)]
    [InlineData(BillingDocumentEventKind.CreditNoteVoided, true)]
    [InlineData((BillingDocumentEventKind)99, true)]
    public async Task UnroutableEvent_IsIgnored(BillingDocumentEventKind kind, bool documentIsInvoice)
    {
        await using var fixture = await PluginFixture.StartAsync();
        BillingDocument document = documentIsInvoice ? BillingSamples.Invoice() : BillingSamples.CreditNote();

        await fixture.DeliverAsync(BillingSamples.Event(kind, document));

        fixture.Server.Requests.Should().BeEmpty();
    }

    /// <summary>A credit note whose taxes are not mapped is not posted, whatever its kind of event.</summary>
    [Fact]
    public async Task CreditNote_WithAnUnmappedTax_PostsNothing()
    {
        await using var fixture = await PluginFixture.StartAsync(taxMap: string.Empty);

        var act = () => fixture.DeliverAsync(
            BillingSamples.Event(BillingDocumentEventKind.CreditNoteIssued, BillingSamples.CreditNote()));

        await act.Should().ThrowAsync<XeroSyncPendingException>();
        fixture.Server.Requests.Should().BeEmpty();
    }
}
