using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

/// <summary>Builds billing documents and events the way the host sends them.</summary>
internal static class BillingSamples
{
    /// <summary>The panel client of the samples.</summary>
    public const int ClientId = 42;

    /// <summary>The panel invoice of the samples.</summary>
    public const int InvoiceId = 1001;

    /// <summary>The panel credit note of the samples.</summary>
    public const int CreditNoteId = 2001;

    /// <summary>The number the client sees on the sample invoice.</summary>
    public const string InvoiceNumber = "INV-2026-1001";

    /// <summary>The billing party of the samples.</summary>
    /// <param name="email">The billing e-mail address.</param>
    /// <returns>The party.</returns>
    public static BillingParty Client(string email = "billing@acme.example")
    {
        return new BillingParty(
            ClientId,
            "client-ref",
            "Acme Ltd",
            "Acme Ltd",
            email,
            "GB123456789",
            new BillingAddress("1 High Street", null, "London", null, "N1 1AA", "GB"));
    }

    /// <summary>Builds a line whose taxes are charged on its net amount.</summary>
    /// <param name="id">The line id.</param>
    /// <param name="quantity">The quantity.</param>
    /// <param name="unitPrice">The unit price.</param>
    /// <param name="discountPercent">The discount in percent.</param>
    /// <param name="taxes">The taxes: name, rate in percent and jurisdiction; none for an untaxed line.</param>
    /// <returns>The line.</returns>
    public static BillingDocumentLine Line(
        int id, decimal quantity, decimal unitPrice, decimal discountPercent = 0, params (string Name, decimal Rate, string? Jurisdiction)[] taxes)
    {
        var net = Math.Round(quantity * unitPrice * (1 - (discountPercent / 100m)), 2, MidpointRounding.AwayFromZero);
        var taxLines = taxes
            .Select(tax => new BillingTaxLine(
                tax.Name, tax.Rate, tax.Jurisdiction, net, Math.Round(net * tax.Rate / 100m, 2, MidpointRounding.AwayFromZero), false))
            .ToList();
        return new BillingDocumentLine(
            id, $"Hosting {id}", quantity, unitPrice, discountPercent, net, taxLines.Sum(tax => tax.Amount), taxLines, 7, "service");
    }

    /// <summary>Builds a line with 20 percent VAT in Great Britain.</summary>
    /// <param name="id">The line id.</param>
    /// <param name="quantity">The quantity.</param>
    /// <param name="unitPrice">The unit price.</param>
    /// <param name="discountPercent">The discount in percent.</param>
    /// <returns>The line.</returns>
    public static BillingDocumentLine VatLine(int id, decimal quantity, decimal unitPrice, decimal discountPercent = 0)
    {
        return Line(id, quantity, unitPrice, discountPercent, ("VAT", 20m, "GB"));
    }

    /// <summary>Builds an invoice; by default one line of 2 x 20.00 with 20 percent VAT, so 40.00 net and 48.00 total.</summary>
    /// <param name="version">The document version.</param>
    /// <param name="status">The status.</param>
    /// <param name="lines">The lines, or <see langword="null"/> for the default one.</param>
    /// <param name="payments">The payments.</param>
    /// <param name="refunds">The refunds.</param>
    /// <param name="taxInclusive">Whether prices include tax.</param>
    /// <param name="client">The client, or <see langword="null"/> for the sample one.</param>
    /// <param name="currency">The currency.</param>
    /// <returns>The invoice.</returns>
    public static BillingDocument Invoice(
        long version = 1,
        BillingDocumentStatus status = BillingDocumentStatus.Open,
        IReadOnlyList<BillingDocumentLine>? lines = null,
        IReadOnlyList<BillingPayment>? payments = null,
        IReadOnlyList<BillingRefund>? refunds = null,
        bool taxInclusive = false,
        BillingParty? client = null,
        string currency = "USD")
    {
        lines ??= [VatLine(1, 2, 20m)];
        payments ??= [];
        refunds ??= [];
        var subTotal = lines.Sum(line => line.NetAmount);
        var tax = lines.Sum(line => line.TaxAmount);
        var paid = payments.Sum(payment => payment.IsReversal ? -payment.Amount : payment.Amount);
        return new BillingDocument(
            BillingDocumentKind.Invoice,
            InvoiceId,
            InvoiceNumber,
            status,
            currency,
            PluginFixture.Now,
            PluginFixture.Now.AddDays(14),
            null,
            taxInclusive,
            subTotal,
            tax,
            0m,
            taxInclusive ? subTotal : subTotal + tax,
            paid,
            refunds.Sum(refund => refund.Amount),
            lines,
            client ?? Client(),
            null,
            payments,
            refunds,
            version);
    }

    /// <summary>Builds a credit note of the sample invoice; by default one line of 1 x 10.00 with 20 percent VAT.</summary>
    /// <param name="version">The document version.</param>
    /// <param name="status">The status.</param>
    /// <param name="lines">The lines, or <see langword="null"/> for the default one.</param>
    /// <returns>The credit note.</returns>
    public static BillingDocument CreditNote(
        long version = 1, BillingDocumentStatus status = BillingDocumentStatus.Open, IReadOnlyList<BillingDocumentLine>? lines = null)
    {
        lines ??= [VatLine(1, 1, 10m)];
        var subTotal = lines.Sum(line => line.NetAmount);
        var tax = lines.Sum(line => line.TaxAmount);
        return new BillingDocument(
            BillingDocumentKind.CreditNote,
            CreditNoteId,
            "CN-2026-2001",
            status,
            "USD",
            PluginFixture.Now.AddDays(3),
            null,
            null,
            false,
            subTotal,
            tax,
            0m,
            subTotal + tax,
            0m,
            0m,
            lines,
            Client(),
            InvoiceId,
            [],
            [],
            version);
    }

    /// <summary>Builds a payment of the sample invoice, or a reversal.</summary>
    /// <param name="id">The payment id.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="receivedAt">When it was received.</param>
    /// <param name="isReversal">Whether it takes a payment back.</param>
    /// <param name="currency">The currency.</param>
    /// <returns>The payment.</returns>
    public static BillingPayment Payment(
        int id, decimal amount, DateTimeOffset receivedAt, bool isReversal = false, string currency = "USD")
    {
        return new BillingPayment(id, amount, currency, receivedAt, "stripe", 0m, null, isReversal);
    }

    /// <summary>Builds a refund of the sample invoice.</summary>
    /// <param name="id">The refund id.</param>
    /// <param name="amount">The amount this refund returned.</param>
    /// <param name="refundedAt">When it was recorded.</param>
    /// <param name="creditNoteId">The credit note issued for it, or <see langword="null"/>.</param>
    /// <returns>The refund.</returns>
    public static BillingRefund Refund(int id, decimal amount, DateTimeOffset refundedAt, int? creditNoteId = null)
    {
        return new BillingRefund(id, amount, "USD", refundedAt, "stripe", null, creditNoteId);
    }

    /// <summary>Builds an event for a document.</summary>
    /// <param name="kind">What happened.</param>
    /// <param name="document">The document after the change.</param>
    /// <param name="payment">The payment of the event, or <see langword="null"/>.</param>
    /// <param name="refund">The refund of the event, or <see langword="null"/>.</param>
    /// <returns>The event.</returns>
    public static BillingDocumentEvent Event(
        BillingDocumentEventKind kind, BillingDocument document, BillingPayment? payment = null, BillingRefund? refund = null)
    {
        return new BillingDocumentEvent(
            $"billing:{document.Kind}:{document.DocumentId}:{kind}:v{document.Version}", kind, PluginFixture.Now, document, payment, refund);
    }
}
