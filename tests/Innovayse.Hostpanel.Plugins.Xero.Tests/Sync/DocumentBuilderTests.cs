using Hostpanel.Sdk.Plugins.Accounting;
using Innovayse.Hostpanel.Plugins.Xero.Settings;
using Innovayse.Hostpanel.Plugins.Xero.Sync;
using Innovayse.Hostpanel.Plugins.Xero.Tests.Support;
using Innovayse.Hostpanel.Plugins.Xero.Vendor;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Sync;

/// <summary>How billing documents become Xero documents.</summary>
public sealed class DocumentBuilderTests
{
    /// <summary>The mapping used.</summary>
    private static readonly CurrencyAccounts Accounts = new("USD", "200", "090");

    /// <summary>The tax map used.</summary>
    private static readonly TaxMap Taxes = TaxMapParser.Parse("OUTPUT2 = VAT|20|GB");

    /// <summary>A line keeps its quantity, its unit price and its discount, and its own tax amount.</summary>
    [Fact]
    public void Lines_KeepQuantityUnitPriceDiscountAndTax()
    {
        var document = BillingSamples.Invoice(lines: [BillingSamples.VatLine(1, 3, 9.99m, 10m)]);

        var line = DocumentBuilder.Lines(document, Accounts, Taxes).Single();

        line.Quantity.Should().Be(3);
        line.UnitAmount.Should().Be(9.99m);
        line.DiscountRate.Should().Be(10m);
        line.TaxAmount.Should().Be(document.Lines[0].TaxAmount);
        line.AccountCode.Should().Be("200");
        line.TaxType.Should().Be("OUTPUT2");
    }

    /// <summary>A line with no text still gets a description, and a long text is cut to what Xero accepts.</summary>
    [Fact]
    public void Lines_ShapeTheDescription()
    {
        var blank = BillingSamples.VatLine(7, 1, 1m) with { Description = "  " };
        var longText = BillingSamples.VatLine(8, 1, 1m) with { Description = new string('x', 5000) };

        var lines = DocumentBuilder.Lines(BillingSamples.Invoice(lines: [blank, longText]), Accounts, Taxes);

        lines[0].Description.Should().Be("Line 7");
        lines[1].Description.Should().HaveLength(4000);
    }

    /// <summary>The contact carries what the panel shares, and its name carries the number so same-named clients stay apart.</summary>
    [Fact]
    public void Contact_IsBuiltFromTheBillingParty()
    {
        var contact = DocumentBuilder.Contact(BillingSamples.Client());

        contact.Name.Should().Be("Acme Ltd (HP-C42)");
        contact.ContactNumber.Should().Be("HP-C42");
        contact.Email.Should().Be("billing@acme.example");
        contact.TaxNumber.Should().Be("GB123456789");
        contact.Address.Should().Be(new AddressDraft("1 High Street", null, "London", null, "N1 1AA", "GB"));
    }

    /// <summary>Absent or blank personal values are left out, and an empty address is no address.</summary>
    [Fact]
    public void Contact_LeavesOutWhatIsAbsent()
    {
        var party = new BillingParty(7, "ref", "  Solo  ", null, " ", null, new BillingAddress(null, "", null, null, null, null));

        var contact = DocumentBuilder.Contact(party);

        contact.Name.Should().Be("Solo (HP-C7)");
        contact.Email.Should().BeNull();
        contact.TaxNumber.Should().BeNull();
        contact.Address.Should().BeNull();
    }

    /// <summary>The fingerprint changes with the contact and never shows it.</summary>
    [Fact]
    public void Fingerprint_ChangesWithTheContact()
    {
        var one = DocumentBuilder.Fingerprint(DocumentBuilder.Contact(BillingSamples.Client()));
        var same = DocumentBuilder.Fingerprint(DocumentBuilder.Contact(BillingSamples.Client()));
        var other = DocumentBuilder.Fingerprint(DocumentBuilder.Contact(BillingSamples.Client("other@acme.example")));

        same.Should().Be(one);
        other.Should().NotBe(one);
        one.Should().NotContain("acme");
    }

    /// <summary>The parts of a split refund add up to the refund exactly, and the last part takes the rounding.</summary>
    [Fact]
    public void RefundCreditNote_AddsUpToTheRefund()
    {
        var invoice = BillingSamples.Invoice(lines: [BillingSamples.VatLine(1, 1, 10m), BillingSamples.VatLine(2, 1, 10m), BillingSamples.VatLine(3, 1, 10m)]);
        var lines = DocumentBuilder.Lines(invoice, Accounts, Taxes);
        var refund = new RefundEntry(7001, 10.00m, PluginFixture.Now, null, null, false);

        var note = DocumentBuilder.RefundCreditNote(invoice, refund, "contact", lines)!;

        note.LineAmounts.Should().Be(LineAmountMode.Inclusive);
        note.Number.Should().Be("HP-1001-R7001");
        note.Lines.Sum(line => line.UnitAmount).Should().Be(10.00m);
        note.Lines.Select(line => line.UnitAmount).Should().Equal(3.33m, 3.33m, 3.34m);
    }

    /// <summary>An invoice with nothing to split a refund over gives no credit note.</summary>
    [Fact]
    public void RefundCreditNote_OfAnInvoiceWithoutLines_IsNull()
    {
        var invoice = BillingSamples.Invoice(lines: []);
        var refund = new RefundEntry(7001, 10.00m, PluginFixture.Now, null, null, false);

        DocumentBuilder.RefundCreditNote(invoice, refund, "contact", []).Should().BeNull();
    }
}
