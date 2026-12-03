using System.Text.Json;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.Xero.Sync;
using Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Sync;

/// <summary>The invoice sync against a <see cref="StubHttpServer"/> standing in for Xero.</summary>
public sealed class InvoiceSyncTests
{
    /// <summary>
    /// An issued invoice creates the contact from the billing party and the invoice from the document: real quantity, unit
    /// price and tax of the line, its number as the reference, each write with its idempotency key.
    /// </summary>
    [Fact]
    public async Task IssuedInvoice_CreatesTheContactAndTheInvoice_FromTheDocument()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.EnqueueFirstSync();

        await fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice()));

        var calls = fixture.Server.Requests;
        calls.Select(call => call.Method).Should().Equal("GET", "PUT", "GET", "PUT");
        calls[0].PathAndQuery.Should().StartWith("/api.xro/2.0/Contacts?where=");
        calls[1].PathAndQuery.Should().Be("/api.xro/2.0/Contacts");
        calls[2].PathAndQuery.Should().Be("/api.xro/2.0/Invoices?InvoiceNumbers=HP-1001");
        calls[3].PathAndQuery.Should().Be("/api.xro/2.0/Invoices?unitdp=4");
        calls.Should().OnlyContain(call => call.Header("Authorization") == "Bearer " + PluginFixture.SeededAccessToken);
        calls.Should().OnlyContain(call => call.Header("xero-tenant-id") == XeroReplies.TenantId);
        calls.Where(call => call.Method == "PUT").Select(call => call.Header("Idempotency-Key")).Should().Equal(
            IdempotencyKeys.Contact(PluginFixture.ClientId), IdempotencyKeys.Invoice(PluginFixture.InvoiceId));
        calls.Where(call => call.Method == "GET").Should().OnlyContain(call => call.Header("Idempotency-Key") == null);

        var contact = calls[1].Json().GetProperty("Contacts")[0];
        contact.GetProperty("Name").GetString().Should().Be("Acme Ltd (HP-C42)");
        contact.GetProperty("ContactNumber").GetString().Should().Be("HP-C42");
        contact.GetProperty("EmailAddress").GetString().Should().Be("billing@acme.example");
        contact.GetProperty("TaxNumber").GetString().Should().Be("GB123456789");
        var address = contact.GetProperty("Addresses")[0];
        address.GetProperty("AddressLine1").GetString().Should().Be("1 High Street");
        address.GetProperty("City").GetString().Should().Be("London");
        address.GetProperty("PostalCode").GetString().Should().Be("N1 1AA");
        address.GetProperty("Country").GetString().Should().Be("GB");
        address.TryGetProperty("AddressLine2", out _).Should().BeFalse();

        var sent = calls[3].Json().GetProperty("Invoices")[0];
        sent.GetProperty("Type").GetString().Should().Be("ACCREC");
        sent.GetProperty("InvoiceNumber").GetString().Should().Be("HP-1001");
        sent.GetProperty("Reference").GetString().Should().Be(BillingSamples.InvoiceNumber);
        sent.GetProperty("Contact").GetProperty("ContactID").GetString().Should().Be(XeroReplies.ContactId);
        sent.GetProperty("CurrencyCode").GetString().Should().Be("USD");
        sent.GetProperty("Status").GetString().Should().Be("AUTHORISED");
        sent.GetProperty("LineAmountTypes").GetString().Should().Be("Exclusive");
        sent.GetProperty("Date").GetString().Should().Be("2026-12-01");
        sent.GetProperty("DueDate").GetString().Should().Be("2026-12-15");
        var line = sent.GetProperty("LineItems")[0];
        line.GetProperty("Description").GetString().Should().Be("Hosting 1");
        line.GetProperty("Quantity").GetDecimal().Should().Be(2);
        line.GetProperty("UnitAmount").GetDecimal().Should().Be(20.00m);
        line.GetProperty("AccountCode").GetString().Should().Be("200");
        line.GetProperty("TaxType").GetString().Should().Be("OUTPUT2");
        line.GetProperty("TaxAmount").GetDecimal().Should().Be(8.00m);
        line.TryGetProperty("DiscountRate", out _).Should().BeFalse();

        var view = await fixture.InvoiceViewAsync();
        view.GetProperty("state").GetString().Should().Be("synced");
        view.GetProperty("xeroId").GetString().Should().Be(XeroReplies.InvoiceId);
        view.GetProperty("lastError").ValueKind.Should().Be(JsonValueKind.Null);
    }

    /// <summary>The line amount type comes from the document, not from a setting.</summary>
    [Fact]
    public async Task TaxInclusiveDocument_SendsInclusiveLineAmounts()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.EnqueueFirstSync();

        await fixture.DeliverAsync(
            BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice(taxInclusive: true)));

        fixture.Server.Requests[3].Json().GetProperty("Invoices")[0].GetProperty("LineAmountTypes").GetString().Should().Be("Inclusive");
    }

    /// <summary>A discounted line keeps its quantity, its unit price, its discount and its own tax.</summary>
    [Fact]
    public async Task DiscountedLine_SendsQuantityUnitPriceDiscountAndTax()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.EnqueueFirstSync();
        var invoice = BillingSamples.Invoice(lines: [BillingSamples.VatLine(1, 3, 10m, 10m)]);

        await fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, invoice));

        var line = fixture.Server.Requests[3].Json().GetProperty("Invoices")[0].GetProperty("LineItems")[0];
        line.GetProperty("Quantity").GetDecimal().Should().Be(3);
        line.GetProperty("UnitAmount").GetDecimal().Should().Be(10m);
        line.GetProperty("DiscountRate").GetDecimal().Should().Be(10m);
        line.GetProperty("TaxAmount").GetDecimal().Should().Be(5.40m);
    }

    /// <summary>A redelivery of a synced event asks Xero nothing and creates nothing.</summary>
    [Fact]
    public async Task RepeatedEvent_OfASyncedInvoice_SendsNothing()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync();

        await fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice()));

        fixture.Server.Requests.Should().HaveCount(seeded);
    }

    /// <summary>
    /// Each payment is recorded with its own amount and date, keyed by its payment id; the payment writes no invoice,
    /// because nothing on the invoice changed.
    /// </summary>
    [Fact]
    public async Task PaidInvoice_RecordsEachPaymentWithItsOwnAmountAndDate()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync();
        fixture.Server.Enqueue(XeroReplies.PaymentCreated);
        fixture.Server.Enqueue(XeroReplies.PaymentCreated);
        var first = BillingSamples.Payment(9001, 20.00m, PluginFixture.Now.AddDays(1));
        var second = BillingSamples.Payment(9002, 28.00m, PluginFixture.Now.AddDays(2));

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.InvoicePaid,
            BillingSamples.Invoice(version: 2, status: BillingDocumentStatus.Settled, payments: [first, second])));

        var calls = fixture.Server.Requests.Skip(seeded).ToList();
        calls.Select(call => call.Method).Should().Equal("PUT", "PUT");
        calls.Should().OnlyContain(call => call.PathAndQuery == "/api.xro/2.0/Payments");
        calls.Select(call => call.Header("Idempotency-Key")).Should().Equal(
            IdempotencyKeys.Payment(PluginFixture.InvoiceId, 9001), IdempotencyKeys.Payment(PluginFixture.InvoiceId, 9002));
        var payments = calls.Select(call => call.Json().GetProperty("Payments")[0]).ToList();
        payments.Select(payment => payment.GetProperty("Amount").GetDecimal()).Should().Equal(20.00m, 28.00m);
        payments.Select(payment => payment.GetProperty("Date").GetString()).Should().Equal("2026-12-02", "2026-12-03");
        payments.Should().OnlyContain(payment =>
            payment.GetProperty("Invoice").GetProperty("InvoiceID").GetString() == XeroReplies.InvoiceId
            && payment.GetProperty("Account").GetProperty("Code").GetString() == "090");
    }

    /// <summary>An invoice that changed is written over the one in Xero, under a key of its version.</summary>
    [Fact]
    public async Task UpdatedInvoice_WritesTheNewLines_AndNothingElse()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync();
        fixture.Server.Enqueue(XeroReplies.Updated);

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.InvoiceUpdated, BillingSamples.Invoice(version: 2, lines: [BillingSamples.VatLine(1, 3, 20m)])));

        var calls = fixture.Server.Requests.Skip(seeded).ToList();
        calls.Should().ContainSingle();
        calls[0].Method.Should().Be("POST");
        calls[0].PathAndQuery.Should().Be($"/api.xro/2.0/Invoices/{XeroReplies.InvoiceId}?unitdp=4");
        calls[0].Header("Idempotency-Key").Should().Be(IdempotencyKeys.InvoiceUpdate(PluginFixture.InvoiceId, 2));
        var sent = calls[0].Json().GetProperty("Invoices")[0];
        sent.GetProperty("InvoiceID").GetString().Should().Be(XeroReplies.InvoiceId);
        sent.GetProperty("LineItems")[0].GetProperty("Quantity").GetDecimal().Should().Be(3);
    }

    /// <summary>A changed client is written to the contact, and an unchanged one is not.</summary>
    [Fact]
    public async Task ChangedClient_UpdatesTheContact()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync();
        fixture.Server.Enqueue(XeroReplies.Updated);

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.InvoiceUpdated,
            BillingSamples.Invoice(version: 2, client: BillingSamples.Client("accounts@acme.example"))));

        var calls = fixture.Server.Requests.Skip(seeded).ToList();
        calls.Should().ContainSingle();
        calls[0].Method.Should().Be("POST");
        calls[0].PathAndQuery.Should().Be("/api.xro/2.0/Contacts");
        calls[0].Header("Idempotency-Key").Should().Be(IdempotencyKeys.ContactUpdate(PluginFixture.ClientId, "i1001", 2));
        var contact = calls[0].Json().GetProperty("Contacts")[0];
        contact.GetProperty("ContactID").GetString().Should().Be(XeroReplies.ContactId);
        contact.GetProperty("EmailAddress").GetString().Should().Be("accounts@acme.example");
    }

    /// <summary>
    /// When Xero cannot be reached the invoice stays queued, nothing is reported as synced, and the host is told to
    /// redeliver. The next delivery finds no invoice in Xero and creates it with the same idempotency key.
    /// </summary>
    [Fact]
    public async Task VendorDown_KeepsTheInvoiceQueued_AndARedeliveryUsesTheSameKey()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.Server.Enqueue(XeroReplies.NoContacts);
        fixture.Server.Enqueue(XeroReplies.ContactCreated);
        fixture.Server.Enqueue(XeroReplies.NoInvoices);
        fixture.Server.Enqueue(XeroReplies.Unavailable);
        var issued = BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice());

        var first = () => fixture.DeliverAsync(issued);
        await first.Should().ThrowAsync<XeroSyncPendingException>();

        var queued = await fixture.InvoiceViewAsync();
        queued.GetProperty("state").GetString().Should().Be("queued");
        queued.GetProperty("lastError").GetString().Should().Be(SyncErrorCodes.VendorUnavailable);

        fixture.Server.Enqueue(XeroReplies.NoInvoices);
        fixture.Server.Enqueue(XeroReplies.InvoiceCreated);
        await fixture.DeliverAsync(issued);

        (await fixture.InvoiceViewAsync()).GetProperty("state").GetString().Should().Be("synced");
        var invoiceCreates = fixture.Server.Requests
            .Where(call => call.Method == "PUT" && call.PathAndQuery.StartsWith("/api.xro/2.0/Invoices", StringComparison.Ordinal))
            .ToList();
        invoiceCreates.Should().HaveCount(2);
        invoiceCreates.Select(call => call.Header("Idempotency-Key")).Distinct().Should().ContainSingle()
            .Which.Should().Be(IdempotencyKeys.Invoice(PluginFixture.InvoiceId));
        fixture.Server.Requests.Count(call => call.PathAndQuery.StartsWith("/api.xro/2.0/Contacts", StringComparison.Ordinal))
            .Should().Be(2, "the contact id is kept after the first attempt");
    }

    /// <summary>An invoice Xero already holds (an earlier attempt whose answer was lost) is brought up to date, not created again.</summary>
    [Fact]
    public async Task InvoiceFoundInXero_IsWrittenOver_NotCreatedAgain()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.Server.Enqueue(XeroReplies.NoContacts);
        fixture.Server.Enqueue(XeroReplies.ContactCreated);
        fixture.Server.Enqueue(XeroReplies.InvoiceCreated);
        fixture.Server.Enqueue(XeroReplies.Updated);

        await fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice()));

        fixture.Server.Requests.Should().NotContain(call =>
            call.Method == "PUT" && call.PathAndQuery.StartsWith("/api.xro/2.0/Invoices", StringComparison.Ordinal));
        fixture.Server.Requests[^1].PathAndQuery.Should().Be($"/api.xro/2.0/Invoices/{XeroReplies.InvoiceId}?unitdp=4");
    }

    /// <summary>A document Xero refuses is marked failed with Xero's message, and the host is told to redeliver.</summary>
    [Fact]
    public async Task VendorError_MarksTheInvoiceFailed_WithTheVendorMessage()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.Server.Enqueue(XeroReplies.NoContacts);
        fixture.Server.Enqueue(XeroReplies.Rejected);

        var act = () => fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice()));

        await act.Should().ThrowAsync<XeroSyncPendingException>();
        var view = await fixture.InvoiceViewAsync();
        view.GetProperty("state").GetString().Should().Be("failed");
        view.GetProperty("lastError").GetString().Should().Be(SyncErrorCodes.VendorRejected);
        view.GetProperty("detail").GetString().Should().StartWith("The contact name Buzz Lightyear is already assigned");
    }

    /// <summary>An invoice in a currency the operator did not map is never posted.</summary>
    [Fact]
    public async Task UnmappedCurrency_PostsNothing()
    {
        await using var fixture = await PluginFixture.StartAsync();

        var act = () => fixture.DeliverAsync(
            BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice(currency: "EUR")));

        await act.Should().ThrowAsync<XeroSyncPendingException>();
        fixture.Server.Requests.Should().BeEmpty();
        var view = await fixture.InvoiceViewAsync();
        view.GetProperty("lastError").GetString().Should().Be(SyncErrorCodes.CurrencyNotMapped);
        view.GetProperty("detail").GetString().Should().Be("EUR");
    }

    /// <summary>Without a connection nothing is sent and the invoice waits.</summary>
    [Fact]
    public async Task NotConnected_PostsNothing()
    {
        await using var fixture = await PluginFixture.StartAsync(connected: false);

        var act = () => fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice()));

        await act.Should().ThrowAsync<XeroSyncPendingException>();
        fixture.Server.Requests.Should().BeEmpty();
    }
}
