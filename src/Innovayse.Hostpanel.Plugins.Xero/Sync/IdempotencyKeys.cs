using System.Globalization;

namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>
/// The idempotency keys and document numbers of the sync, built only from panel ids, so a retry of a step sends the
/// same key and the same number and Xero never records a second invoice, payment or credit note. Every key is well
/// under the 128 characters Xero allows.
/// </summary>
public static class IdempotencyKeys
{
    /// <summary>The prefix of every key; the version changes only if the meaning of a key changes.</summary>
    private const string Prefix = "hostpanel-xero-v1";

    /// <summary>The prefix of every document and contact number.</summary>
    private const string NumberPrefix = "HP";

    /// <summary>The key of creating a client contact.</summary>
    /// <param name="clientId">The panel client id.</param>
    /// <returns>The key.</returns>
    public static string Contact(int clientId)
    {
        return Build($"contact-{clientId}");
    }

    /// <summary>The key of changing a client contact because of one version of one document.</summary>
    /// <param name="clientId">The panel client id.</param>
    /// <param name="documentCode">The document code: <c>i</c> or <c>c</c> (invoice or credit note) and its id.</param>
    /// <param name="version">The document version.</param>
    /// <returns>The key.</returns>
    public static string ContactUpdate(int clientId, string documentCode, long version)
    {
        return Build($"contact-{clientId}-{documentCode}-v{version}");
    }

    /// <summary>The key of creating an invoice.</summary>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <returns>The key.</returns>
    public static string Invoice(int invoiceId)
    {
        return Build($"invoice-{invoiceId}");
    }

    /// <summary>The key of writing one version of an invoice over the one in Xero.</summary>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <param name="version">The document version.</param>
    /// <returns>The key.</returns>
    public static string InvoiceUpdate(int invoiceId, long version)
    {
        return Build($"invoice-{invoiceId}-v{version}");
    }

    /// <summary>The key of voiding an invoice.</summary>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <returns>The key.</returns>
    public static string InvoiceVoid(int invoiceId)
    {
        return Build($"invoice-{invoiceId}-void");
    }

    /// <summary>The key of recording one payment.</summary>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <param name="paymentId">The panel payment id.</param>
    /// <returns>The key.</returns>
    public static string Payment(int invoiceId, int paymentId)
    {
        return Build($"invoice-{invoiceId}-payment-{paymentId}");
    }

    /// <summary>The key of taking back one payment.</summary>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <param name="reversalId">The panel id of the reversal entry.</param>
    /// <returns>The key.</returns>
    public static string PaymentReversal(int invoiceId, int reversalId)
    {
        return Build($"invoice-{invoiceId}-payment-{reversalId}-reversal");
    }

    /// <summary>The key of creating the credit note of a panel credit note.</summary>
    /// <param name="creditNoteId">The panel credit note id.</param>
    /// <returns>The key.</returns>
    public static string CreditNote(int creditNoteId)
    {
        return Build($"creditnote-{creditNoteId}");
    }

    /// <summary>The key of voiding a credit note.</summary>
    /// <param name="creditNoteId">The panel credit note id.</param>
    /// <returns>The key.</returns>
    public static string CreditNoteVoid(int creditNoteId)
    {
        return Build($"creditnote-{creditNoteId}-void");
    }

    /// <summary>The key of creating the credit note of a refund that has no panel credit note.</summary>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <param name="refundId">The panel refund id.</param>
    /// <returns>The key.</returns>
    public static string RefundCreditNote(int invoiceId, int refundId)
    {
        return Build($"invoice-{invoiceId}-refund-{refundId}");
    }

    /// <summary>The key of paying out the credit note of a refund.</summary>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <param name="refundId">The panel refund id.</param>
    /// <returns>The key.</returns>
    public static string RefundPayment(int invoiceId, int refundId)
    {
        return Build($"invoice-{invoiceId}-refund-{refundId}-payment");
    }

    /// <summary>The <c>ContactNumber</c> of a client.</summary>
    /// <param name="clientId">The panel client id.</param>
    /// <returns>The number.</returns>
    public static string ContactNumber(int clientId)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{NumberPrefix}-C{clientId}");
    }

    /// <summary>The <c>InvoiceNumber</c> of a panel invoice.</summary>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <returns>The number.</returns>
    public static string InvoiceNumber(int invoiceId)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{NumberPrefix}-{invoiceId}");
    }

    /// <summary>The <c>CreditNoteNumber</c> of a panel credit note.</summary>
    /// <param name="creditNoteId">The panel credit note id.</param>
    /// <returns>The number.</returns>
    public static string CreditNoteNumber(int creditNoteId)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{NumberPrefix}-CN{creditNoteId}");
    }

    /// <summary>The <c>CreditNoteNumber</c> of a refund that has no panel credit note.</summary>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <param name="refundId">The panel refund id.</param>
    /// <returns>The number.</returns>
    public static string RefundCreditNoteNumber(int invoiceId, int refundId)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{NumberPrefix}-{invoiceId}-R{refundId}");
    }

    /// <summary>Joins the prefix and a step.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The key.</returns>
    private static string Build(FormattableString step)
    {
        return Prefix + ":" + step.ToString(CultureInfo.InvariantCulture);
    }
}
