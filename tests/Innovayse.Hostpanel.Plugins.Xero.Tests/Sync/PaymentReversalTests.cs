using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.Xero.Sync;
using Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Sync;

/// <summary>Taking a payment back: matched to exactly one payment, or left to the administrator, never guessed.</summary>
public sealed class PaymentReversalTests
{
    /// <summary>A reversal names no payment, so two payments of its amount leave it unmatched: nothing is deleted and the delivery is acknowledged.</summary>
    [Fact]
    public async Task ReversalMatchingTwoPayments_IsLeftToTheAdministrator()
    {
        await using var fixture = await PluginFixture.StartAsync();
        await fixture.SeedInvoiceAsync();
        fixture.Server.Enqueue(XeroReplies.PaymentCreated);
        fixture.Server.Enqueue(XeroReplies.PaymentCreated);
        var first = BillingSamples.Payment(9001, 24m, PluginFixture.Now.AddDays(1));
        var second = BillingSamples.Payment(9002, 24m, PluginFixture.Now.AddDays(2));
        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.InvoicePaid,
            BillingSamples.Invoice(version: 2, status: BillingDocumentStatus.Settled, payments: [first, second])));
        var before = fixture.Server.Requests.Count;
        var reversal = BillingSamples.Payment(9003, 24m, PluginFixture.Now.AddDays(3), isReversal: true);

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.PaymentReversed, BillingSamples.Invoice(version: 3, payments: [first, second, reversal]), reversal));

        fixture.Server.Requests.Should().HaveCount(before, "no payment is deleted on a guess");
        var view = await fixture.InvoiceViewAsync();
        view.GetProperty("state").GetString().Should().Be("failed");
        view.GetProperty("lastError").GetString().Should().Be(SyncErrorCodes.ReversalUnmatched);
        view.GetProperty("unmatchedReversals").GetInt32().Should().Be(1);
    }

    /// <summary>A reversal of an amount no payment has is unmatched too.</summary>
    [Fact]
    public async Task ReversalMatchingNoPayment_IsLeftToTheAdministrator()
    {
        await using var fixture = await PluginFixture.StartAsync();
        await fixture.SeedInvoiceAsync();
        var reversal = BillingSamples.Payment(9003, 5m, PluginFixture.Now.AddDays(3), isReversal: true);
        var before = fixture.Server.Requests.Count;

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.PaymentReversed, BillingSamples.Invoice(version: 2, payments: [reversal]), reversal));

        fixture.Server.Requests.Should().HaveCount(before);
        (await fixture.InvoiceViewAsync()).GetProperty("lastError").GetString().Should().Be(SyncErrorCodes.ReversalUnmatched);
    }

    /// <summary>A payment in another currency than the invoice is failed, posts nothing and is not retried.</summary>
    [Fact]
    public async Task PaymentInAnotherCurrency_IsFailedAndNotRetried()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync();
        var payment = BillingSamples.Payment(9001, 48m, PluginFixture.Now.AddDays(1), currency: "EUR");

        await fixture.DeliverAsync(BillingSamples.Event(
            BillingDocumentEventKind.PaymentRecorded, BillingSamples.Invoice(version: 2, payments: [payment]), payment));

        fixture.Server.Requests.Should().HaveCount(seeded);
        (await fixture.InvoiceViewAsync()).GetProperty("lastError").GetString().Should().Be(SyncErrorCodes.CurrencyMismatch);
    }
}
