using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hostpanel.Sdk.Plugins.Accounting;
using Innovayse.Hostpanel.Plugins.Xero.Settings;
using Innovayse.Hostpanel.Plugins.Xero.Vendor;

namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>
/// Turns a billing document into the Xero documents. Every figure comes from the document: quantities, unit prices,
/// discounts and the tax of each line. The only choices made here are the operator's mappings, and a line whose taxes
/// are not mapped stops the whole document instead of being posted with a guessed tax type.
/// </summary>
public static class DocumentBuilder
{
    /// <summary>The decimals of a money amount.</summary>
    private const int MoneyDecimals = 2;

    /// <summary>The longest line description Xero accepts.</summary>
    private const int MaxDescriptionLength = 4000;

    /// <summary>The longest reference Xero accepts.</summary>
    private const int MaxReferenceLength = 255;

    /// <summary>The longest part of a contact name before the contact number is appended.</summary>
    private const int MaxContactNameLength = 200;

    /// <summary>The longest e-mail address Xero accepts.</summary>
    private const int MaxEmailLength = 255;

    /// <summary>The longest tax number Xero accepts.</summary>
    private const int MaxTaxNumberLength = 50;

    /// <summary>The longest address line Xero accepts.</summary>
    private const int MaxAddressLineLength = 500;

    /// <summary>The longest city or region Xero accepts.</summary>
    private const int MaxCityLength = 255;

    /// <summary>The longest postal code Xero accepts.</summary>
    private const int MaxPostalCodeLength = 50;

    /// <summary>The longest country Xero accepts.</summary>
    private const int MaxCountryLength = 50;

    /// <summary>Maps the lines of a document: the account of its currency and the tax type of each line.</summary>
    /// <param name="document">The document.</param>
    /// <param name="accounts">The mapping of the document currency.</param>
    /// <param name="taxes">The tax map.</param>
    /// <returns>The lines, in the order of the document.</returns>
    /// <exception cref="TaxNotMappedException">Thrown when the taxes of a line are not in the tax map.</exception>
    public static IReadOnlyList<LineDraft> Lines(BillingDocument document, CurrencyAccounts accounts, TaxMap taxes)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(taxes);

        return [.. document.Lines.Select(line => Line(line, accounts, taxes))];
    }

    /// <summary>Builds the sales invoice of a document.</summary>
    /// <param name="document">The invoice.</param>
    /// <param name="contactId">The Xero contact.</param>
    /// <param name="lines">The mapped lines of the document.</param>
    /// <returns>The draft.</returns>
    public static SalesDocumentDraft Invoice(BillingDocument document, string contactId, IReadOnlyList<LineDraft> lines)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new SalesDocumentDraft(
            contactId,
            IdempotencyKeys.InvoiceNumber(document.DocumentId),
            Reference(document),
            DateOf(document.IssuedAt),
            document.DueAt is { } due ? DateOf(due) : null,
            document.Currency,
            AmountMode(document),
            lines);
    }

    /// <summary>Builds the sales credit note of a panel credit note.</summary>
    /// <param name="document">The credit note.</param>
    /// <param name="contactId">The Xero contact.</param>
    /// <param name="lines">The mapped lines of the document.</param>
    /// <returns>The draft.</returns>
    public static SalesDocumentDraft CreditNote(BillingDocument document, string contactId, IReadOnlyList<LineDraft> lines)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new SalesDocumentDraft(
            contactId,
            IdempotencyKeys.CreditNoteNumber(document.DocumentId),
            Reference(document),
            DateOf(document.IssuedAt),
            null,
            document.Currency,
            AmountMode(document),
            lines);
    }

    /// <summary>
    /// Builds the credit note of a refund that has no panel credit note. A refund is money that moved, tax included, and
    /// the panel gives no tax breakdown of it, so its amount is split over the lines of the invoice in proportion to
    /// what each line cost (tax included), each part with the tax type and the share of tax of its line. The parts add
    /// up to the refund exactly.
    /// </summary>
    /// <param name="invoice">The invoice.</param>
    /// <param name="refund">The refund.</param>
    /// <param name="contactId">The Xero contact.</param>
    /// <param name="invoiceLines">The mapped lines of the invoice.</param>
    /// <returns>The draft, or <see langword="null"/> when the invoice has nothing to split the refund over.</returns>
    public static SalesDocumentDraft? RefundCreditNote(
        BillingDocument invoice, RefundEntry refund, string contactId, IReadOnlyList<LineDraft> invoiceLines)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(refund);
        ArgumentNullException.ThrowIfNull(invoiceLines);

        var gross = invoiceLines.Select(line => Gross(line, invoice.TaxInclusive)).ToList();
        var total = gross.Sum();
        if (total <= 0 || refund.Amount <= 0)
        {
            return null;
        }

        var description = Limit($"Refund of {invoice.Number}", MaxDescriptionLength) ?? "Refund";
        List<LineDraft> lines = [];
        var last = gross.FindLastIndex(amount => amount > 0);
        var allocated = 0m;
        for (var index = 0; index < invoiceLines.Count; index++)
        {
            var share = index == last
                ? refund.Amount - allocated
                : Math.Round(refund.Amount * gross[index] / total, MoneyDecimals, MidpointRounding.AwayFromZero);
            allocated += share;
            if (share == 0 || gross[index] <= 0 || index > last)
            {
                continue;
            }

            var tax = Math.Round(invoiceLines[index].TaxAmount * share / gross[index], MoneyDecimals, MidpointRounding.AwayFromZero);
            lines.Add(new LineDraft(description, 1, share, 0, invoiceLines[index].AccountCode, invoiceLines[index].TaxType, tax));
        }

        return lines.Count == 0
            ? null
            : new SalesDocumentDraft(
                contactId,
                IdempotencyKeys.RefundCreditNoteNumber(invoice.DocumentId, refund.RefundId),
                Reference(invoice),
                DateOf(refund.RefundedAt),
                null,
                invoice.Currency,
                LineAmountMode.Inclusive,
                lines);
    }

    /// <summary>Builds the Xero contact of a client from what the panel shares about it.</summary>
    /// <param name="party">The client.</param>
    /// <returns>The contact. Its name carries the contact number, so two clients of the same name stay two contacts.</returns>
    public static ContactDraft Contact(BillingParty party)
    {
        ArgumentNullException.ThrowIfNull(party);

        var number = IdempotencyKeys.ContactNumber(party.ClientId);
        var display = Limit(party.DisplayName, MaxContactNameLength) ?? "Client";
        var address = party.Address is { } source
            ? new AddressDraft(
                Limit(source.Line1, MaxAddressLineLength),
                Limit(source.Line2, MaxAddressLineLength),
                Limit(source.City, MaxCityLength),
                Limit(source.Region, MaxCityLength),
                Limit(source.PostalCode, MaxPostalCodeLength),
                Limit(source.CountryCode, MaxCountryLength))
            : null;
        if (address is { Line1: null, Line2: null, City: null, Region: null, PostalCode: null, Country: null })
        {
            address = null;
        }

        return new ContactDraft(
            string.Create(CultureInfo.InvariantCulture, $"{display} ({number})"),
            number,
            Limit(party.Email, MaxEmailLength),
            Limit(party.TaxId, MaxTaxNumberLength),
            address);
    }

    /// <summary>Builds a fingerprint of a draft, so an unchanged draft is not written again.</summary>
    /// <typeparam name="T">The draft type.</typeparam>
    /// <param name="draft">The contact or document draft.</param>
    /// <returns>The SHA-256 of the draft, in hexadecimal.</returns>
    public static string Fingerprint<T>(T draft)
        where T : notnull
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(draft))));
    }

    /// <summary>Gets the reference shown on every Xero document of a panel document: the number the client sees.</summary>
    /// <param name="document">The document.</param>
    /// <returns>The reference.</returns>
    public static string Reference(BillingDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Limit(document.Number, MaxReferenceLength) ?? string.Create(CultureInfo.InvariantCulture, $"{document.Kind} {document.DocumentId}");
    }

    /// <summary>Converts a moment to the UTC date Xero is given.</summary>
    /// <param name="moment">The moment.</param>
    /// <returns>The date.</returns>
    public static DateOnly DateOf(DateTimeOffset moment)
    {
        return DateOnly.FromDateTime(moment.UtcDateTime);
    }

    /// <summary>Maps one line of a document.</summary>
    /// <param name="line">The line.</param>
    /// <param name="accounts">The accounts of the document currency.</param>
    /// <param name="taxes">The tax map.</param>
    /// <returns>The line.</returns>
    /// <exception cref="TaxNotMappedException">Thrown when the taxes of the line are not in the tax map.</exception>
    private static LineDraft Line(BillingDocumentLine line, CurrencyAccounts accounts, TaxMap taxes)
    {
        List<TaxRule> rules = [.. line.Taxes.Select(TaxRule.Of)];
        var taxType = taxes.Find(rules) ?? throw new TaxNotMappedException(string.Join(" + ", rules));
        var description = Limit(line.Description, MaxDescriptionLength)
            ?? string.Create(CultureInfo.InvariantCulture, $"Line {line.LineId}");
        return new LineDraft(
            description, line.Quantity, line.UnitPrice, line.DiscountPercent, accounts.SalesAccountCode, taxType, line.TaxAmount);
    }

    /// <summary>The line amounts of a document as Xero reads them.</summary>
    /// <param name="document">The document.</param>
    /// <returns>Inclusive when the document prices include tax, else exclusive.</returns>
    private static LineAmountMode AmountMode(BillingDocument document)
    {
        return document.TaxInclusive ? LineAmountMode.Inclusive : LineAmountMode.Exclusive;
    }

    /// <summary>What a line costs the client: its amount after discount, plus its tax when the amount excludes tax.</summary>
    /// <param name="line">The mapped line.</param>
    /// <param name="taxInclusive">Whether line amounts include tax.</param>
    /// <returns>The amount.</returns>
    private static decimal Gross(LineDraft line, bool taxInclusive)
    {
        var amount = Math.Round(
            line.Quantity * line.UnitAmount * (1 - (line.DiscountRate / 100m)), MoneyDecimals, MidpointRounding.AwayFromZero);
        return taxInclusive ? amount : amount + line.TaxAmount;
    }

    /// <summary>Drops control characters, trims and shortens a text.</summary>
    /// <param name="text">The text, or <see langword="null"/>.</param>
    /// <param name="maxLength">The longest result.</param>
    /// <returns>The text, or <see langword="null"/> when nothing is left.</returns>
    private static string? Limit(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var clean = new string(text.Where(character => !char.IsControl(character)).ToArray()).Trim();
        if (clean.Length == 0)
        {
            return null;
        }

        return clean.Length <= maxLength ? clean : clean[..maxLength];
    }
}
