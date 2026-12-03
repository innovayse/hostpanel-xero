using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.Xero.Settings;
using Innovayse.Hostpanel.Plugins.Xero.Sync;
using Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Sync;

/// <summary>The tax of each line, mapped by name, rate and jurisdiction to a Xero tax type.</summary>
public sealed class TaxMappingTests
{
    /// <summary>The map of the tests.</summary>
    private const string Map = """
        OUTPUT2 = VAT|20|GB
        OUTPUT3 = Sales tax|7.25|US-CA
        OUTPUT4 = State tax|6|US-CA + City tax|1|US-CA
        OUTPUT5 = Levy|5|
        """;

    /// <summary>Every line gets the tax type of its own taxes: one tax, several taxes in any order, a tax without jurisdiction, no tax.</summary>
    [Fact]
    public async Task EveryLine_GetsTheTaxTypeOfItsOwnTaxes()
    {
        await using var fixture = await PluginFixture.StartAsync(taxMap: Map);
        fixture.EnqueueFirstSync();
        BillingDocumentLine[] lines =
        [
            BillingSamples.VatLine(1, 2, 20m),
            BillingSamples.Line(2, 1, 100m, 0, ("SALES TAX", 7.25m, "US-CA")),
            BillingSamples.Line(3, 1, 50m),
            BillingSamples.Line(4, 1, 100m, 0, ("City tax", 1m, "US-CA"), ("State tax", 6m, "US-CA")),
            BillingSamples.Line(5, 1, 10m, 0, ("Levy", 5m, null)),
        ];

        await fixture.DeliverAsync(
            BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice(lines: lines)));

        var items = fixture.Server.Requests[3].Json().GetProperty("Invoices")[0].GetProperty("LineItems");
        items.EnumerateArray().Select(item => item.GetProperty("TaxType").GetString()).Should().Equal(
            "OUTPUT2", "OUTPUT3", "NONE", "OUTPUT4", "OUTPUT5");
        items[3].GetProperty("TaxAmount").GetDecimal().Should().Be(7.00m, "the sum of the line's two taxes is sent as the panel charged it");
    }

    /// <summary>A tax the operator did not map fails the document with the tax named, and nothing at all is sent.</summary>
    /// <param name="name">The tax name.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="jurisdiction">The jurisdiction.</param>
    /// <param name="described">How the administrator reads the tax.</param>
    [Theory]
    [InlineData("VAT", 19, "DE", "VAT 19% DE")]
    [InlineData("VAT", 19, "GB", "VAT 19% GB")]
    [InlineData("VAT", 20, "FR", "VAT 20% FR")]
    [InlineData("VAT", 20, null, "VAT 20%")]
    [InlineData("GST", 20, "GB", "GST 20% GB")]
    public async Task UnmappedTax_FailsTheInvoice_AndPostsNothing(string name, int rate, string? jurisdiction, string described)
    {
        await using var fixture = await PluginFixture.StartAsync();
        var invoice = BillingSamples.Invoice(lines: [BillingSamples.VatLine(1, 1, 10m), BillingSamples.Line(2, 1, 10m, 0, (name, rate, jurisdiction))]);

        var act = () => fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, invoice));

        await act.Should().ThrowAsync<XeroSyncPendingException>();
        fixture.Server.Requests.Should().BeEmpty("not even the contact is created for a document that cannot be posted");
        var view = await fixture.InvoiceViewAsync();
        view.GetProperty("state").GetString().Should().Be("failed");
        view.GetProperty("lastError").GetString().Should().Be(SyncErrorCodes.TaxNotMapped);
        view.GetProperty("detail").GetString().Should().Be(described);
    }

    /// <summary>A line with two taxes is not mapped by one of them alone.</summary>
    [Fact]
    public async Task LineWithTwoTaxes_NeedsAnEntryForBoth()
    {
        await using var fixture = await PluginFixture.StartAsync(taxMap: "OUTPUT3 = State tax|6|US-CA");
        var invoice = BillingSamples.Invoice(
            lines: [BillingSamples.Line(1, 1, 100m, 0, ("State tax", 6m, "US-CA"), ("City tax", 1m, "US-CA"))]);

        var act = () => fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, invoice));

        await act.Should().ThrowAsync<XeroSyncPendingException>();
        fixture.Server.Requests.Should().BeEmpty();
        (await fixture.InvoiceViewAsync()).GetProperty("detail").GetString().Should().Be("State tax 6% US-CA + City tax 1% US-CA");
    }

    /// <summary>Once the operator maps the tax, the redelivered event posts the document.</summary>
    [Fact]
    public async Task AfterTheMappingIsFixed_TheRedeliveredEventIsPosted()
    {
        await using var fixture = await PluginFixture.StartAsync(taxMap: string.Empty);
        var issued = BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice());
        var first = () => fixture.DeliverAsync(issued);
        await first.Should().ThrowAsync<XeroSyncPendingException>();
        fixture.Server.Requests.Should().BeEmpty();

        // The operator saves the setting; the host loads the plugin again with it.
        using var reloaded = fixture.NewPlugin(fixture.Settings with { Taxes = TaxMapParser.Parse(PluginFixture.DefaultTaxMap) });
        fixture.EnqueueFirstSync();
        await reloaded.OnBillingDocumentEventAsync(issued, CancellationToken.None);

        fixture.Server.Requests.Should().HaveCount(4);
        (await fixture.InvoiceViewAsync()).GetProperty("state").GetString().Should().Be("synced");
    }
}
