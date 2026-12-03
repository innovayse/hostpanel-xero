using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Sync;

/// <summary>A document older than what Xero already holds never overwrites it.</summary>
public sealed class StaleVersionTests
{
    /// <summary>An event whose document version is lower than the written one is acknowledged and writes nothing.</summary>
    [Fact]
    public async Task EventOlderThanTheWrittenVersion_IsSkipped()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync(BillingSamples.Invoice(version: 5));
        var latePayment = BillingSamples.Payment(9001, 10m, PluginFixture.Now.AddDays(1));

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.InvoiceUpdated,
            BillingSamples.Invoice(version: 3, lines: [BillingSamples.VatLine(1, 9, 20m)], payments: [latePayment])));

        fixture.Server.Requests.Should().HaveCount(seeded);
        var view = await fixture.InvoiceViewAsync();
        view.GetProperty("writtenVersion").GetInt64().Should().Be(5);
        view.GetProperty("payments").GetInt32().Should().Be(0);
        view.GetProperty("state").GetString().Should().Be("synced");
    }

    /// <summary>A newer version is applied and moves the written version forward.</summary>
    [Fact]
    public async Task EventNewerThanTheWrittenVersion_IsApplied()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync(BillingSamples.Invoice(version: 2));
        fixture.Server.Enqueue(XeroReplies.Updated);

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.InvoiceUpdated,
            BillingSamples.Invoice(version: 4, lines: [BillingSamples.VatLine(1, 9, 20m)])));

        fixture.Server.Requests.Should().HaveCount(seeded + 1);
        (await fixture.InvoiceViewAsync()).GetProperty("writtenVersion").GetInt64().Should().Be(4);
    }

    /// <summary>A stale event of a credit note is skipped as well.</summary>
    [Fact]
    public async Task StaleCreditNoteEvent_IsSkipped()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.Server.Enqueue(XeroReplies.NoContacts);
        fixture.Server.Enqueue(XeroReplies.ContactCreated);
        fixture.Server.Enqueue(XeroReplies.NoCreditNotes);
        fixture.Server.Enqueue(XeroReplies.CreditNoteCreated);
        await fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.CreditNoteIssued, BillingSamples.CreditNote(version: 4)));
        var before = fixture.Server.Requests.Count;

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.CreditNoteVoided, BillingSamples.CreditNote(version: 2, status: BillingDocumentStatus.Voided)));

        fixture.Server.Requests.Should().HaveCount(before, "a void older than the written credit note must not void it");
    }
}
