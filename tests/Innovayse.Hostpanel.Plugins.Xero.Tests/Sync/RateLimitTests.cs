using System.Net;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.Xero.Sync;
using Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Sync;

/// <summary>The Xero rate limits: 429 with <c>Retry-After</c> and the per-minute counter.</summary>
public sealed class RateLimitTests
{
    /// <summary>After a 429 no call reaches Xero until its <c>Retry-After</c> has passed; the record stays queued.</summary>
    [Fact]
    public async Task TooManyRequests_PausesCallsUntilRetryAfter()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.Server.Enqueue(new StubReply(
            HttpStatusCode.TooManyRequests, "{}", Headers: new Dictionary<string, string> { ["Retry-After"] = "30", ["X-Rate-Limit-Problem"] = "minute" }));

        var first = () => fixture.DeliverAsync(Issued());
        (await first.Should().ThrowAsync<XeroSyncPendingException>()).Which.State.Should().Be(SyncState.Queued);
        fixture.Server.Requests.Should().ContainSingle();

        var second = () => fixture.DeliverAsync(Issued());
        await second.Should().ThrowAsync<XeroSyncPendingException>();
        fixture.Server.Requests.Should().ContainSingle("no call is made while Xero asked to wait");

        fixture.Clock.Advance(TimeSpan.FromSeconds(31));
        var third = () => fixture.DeliverAsync(Issued());
        await third.Should().ThrowAsync<XeroSyncPendingException>();
        fixture.Server.Requests.Should().HaveCount(2);
    }

    /// <summary>A successful answer that says the minute's allowance is spent pauses the next call too.</summary>
    [Fact]
    public async Task SpentMinuteAllowance_PausesTheNextCall()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.Server.Enqueue(new StubReply(
            HttpStatusCode.OK, XeroReplies.NoContacts, Headers: new Dictionary<string, string> { ["X-MinLimit-Remaining"] = "0" }));

        var act = () => fixture.DeliverAsync(Issued());

        await act.Should().ThrowAsync<XeroSyncPendingException>();
        fixture.Server.Requests.Should().ContainSingle();
    }

    /// <summary>Every call carries the tenant header.</summary>
    [Fact]
    public async Task EveryCall_CarriesTheTenantHeader()
    {
        await using var fixture = await PluginFixture.StartAsync();
        _ = await fixture.SeedInvoiceAsync();

        fixture.Server.Requests.Should().OnlyContain(call => call.Header("xero-tenant-id") == XeroReplies.TenantId);
    }

    /// <summary>Builds the event of the invoice every test syncs.</summary>
    /// <returns>The event.</returns>
    private static BillingDocumentEvent Issued()
    {
        return BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice());
    }
}
