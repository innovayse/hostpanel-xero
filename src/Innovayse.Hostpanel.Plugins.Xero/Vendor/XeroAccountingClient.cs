using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Xero.OAuth;

namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>
/// The Xero Accounting API calls of the sync. Every call carries the bearer token and <c>xero-tenant-id</c>; every write
/// carries the caller's <c>Idempotency-Key</c>. A 401 refreshes the token once and repeats the call with the same key. A
/// 429 or a spent minute pauses all calls through the <see cref="XeroRateGate"/>.
/// </summary>
public sealed class XeroAccountingClient
{
    /// <summary>The idempotency header, as the Accounting OpenAPI definition names it.</summary>
    public const string IdempotencyHeader = "Idempotency-Key";

    /// <summary>The tenant header.</summary>
    public const string TenantHeader = "xero-tenant-id";

    /// <summary>The longest idempotency key Xero accepts.</summary>
    public const int MaxIdempotencyKeyLength = 128;

    /// <summary>The Accounting API base path, relative to the API origin.</summary>
    private const string BasePath = "api.xro/2.0/";

    /// <summary>The JSON media type.</summary>
    private const string JsonMediaType = "application/json";

    /// <summary>The sender.</summary>
    private readonly XeroHttp _http;

    /// <summary>The API origin.</summary>
    private readonly Uri _apiOrigin;

    /// <summary>The live access token.</summary>
    private readonly AccessTokenProvider _tokens;

    /// <summary>Keeps the calls inside the Accounting API limits.</summary>
    private readonly XeroRateGate _gate;

    /// <summary>Initializes the client.</summary>
    /// <param name="http">The sender.</param>
    /// <param name="endpoints">The Xero addresses.</param>
    /// <param name="tokens">The live access token.</param>
    /// <param name="gate">Keeps the calls inside the Accounting API limits.</param>
    public XeroAccountingClient(XeroHttp http, XeroEndpoints endpoints, AccessTokenProvider tokens, XeroRateGate gate)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(gate);

        _http = http;
        _gate = gate;
        _apiOrigin = endpoints.ApiOrigin;
        _tokens = tokens;
    }

    /// <summary>Finds a contact by its <c>ContactNumber</c>.</summary>
    /// <param name="contactNumber">The number; letters, digits and dashes only.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The <c>ContactID</c>, or <see langword="null"/>.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    public async Task<string?> FindContactAsync(string contactNumber, CancellationToken ct)
    {
        var path = "Contacts?where=" + Uri.EscapeDataString($"ContactNumber==\"{SafeNumber(contactNumber)}\"");
        var body = await SendAsync(HttpMethod.Get, path, null, null, ct);
        return AccountingReplyReader.ReadFirstId(body, "Contacts", "ContactID");
    }

    /// <summary>Creates a contact (<c>PUT /Contacts</c>).</summary>
    /// <param name="contact">The contact.</param>
    /// <param name="idempotencyKey">The idempotency key.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The <c>ContactID</c>.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    public async Task<string> CreateContactAsync(ContactDraft contact, string idempotencyKey, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(contact);
        var payload = new Dictionary<string, object> { ["Contacts"] = new object[] { ContactPayload(contact) } };
        var body = await SendAsync(HttpMethod.Put, "Contacts", payload, idempotencyKey, ct);
        return AccountingReplyReader.ReadFirstId(body, "Contacts", "ContactID")
            ?? throw new XeroApiException(XeroFault.UnreadableReply);
    }

    /// <summary>Updates a contact (<c>POST /Contacts</c> with its <c>ContactID</c>).</summary>
    /// <param name="contactId">The <c>ContactID</c>.</param>
    /// <param name="contact">The contact as it should now read.</param>
    /// <param name="idempotencyKey">The idempotency key.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when Xero has the change.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    public async Task UpdateContactAsync(string contactId, ContactDraft contact, string idempotencyKey, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(contact);
        var members = ContactPayload(contact);
        members["ContactID"] = SafeGuid(contactId);
        var payload = new Dictionary<string, object> { ["Contacts"] = new object[] { members } };
        _ = await SendAsync(HttpMethod.Post, "Contacts", payload, idempotencyKey, ct);
    }

    /// <summary>Finds a live invoice by its <c>InvoiceNumber</c>.</summary>
    /// <param name="invoiceNumber">The number; letters, digits and dashes only.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The <c>InvoiceID</c>, or <see langword="null"/> when none is live.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    public async Task<string?> FindInvoiceAsync(string invoiceNumber, CancellationToken ct)
    {
        var path = "Invoices?InvoiceNumbers=" + Uri.EscapeDataString(SafeNumber(invoiceNumber));
        var body = await SendAsync(HttpMethod.Get, path, null, null, ct);
        return AccountingReplyReader.ReadFirstLiveId(body, "Invoices", "InvoiceID");
    }

    /// <summary>Creates an authorised sales invoice (<c>PUT /Invoices</c>).</summary>
    /// <param name="draft">The invoice.</param>
    /// <param name="idempotencyKey">The idempotency key.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The <c>InvoiceID</c>.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    public async Task<string> CreateInvoiceAsync(SalesDocumentDraft draft, string idempotencyKey, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var payload = new Dictionary<string, object> { ["Invoices"] = new object[] { InvoicePayload(draft) } };
        var body = await SendAsync(HttpMethod.Put, "Invoices?unitdp=4", payload, idempotencyKey, ct);
        return AccountingReplyReader.ReadFirstLiveId(body, "Invoices", "InvoiceID")
            ?? throw new XeroApiException(XeroFault.UnreadableReply);
    }

    /// <summary>Replaces the lines and dates of an invoice (<c>POST /Invoices/{InvoiceID}</c>).</summary>
    /// <param name="invoiceId">The <c>InvoiceID</c>.</param>
    /// <param name="draft">The invoice as it should now read.</param>
    /// <param name="idempotencyKey">The idempotency key.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when Xero has the change.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    public async Task UpdateInvoiceAsync(string invoiceId, SalesDocumentDraft draft, string idempotencyKey, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var members = InvoicePayload(draft);
        members["InvoiceID"] = SafeGuid(invoiceId);
        var payload = new Dictionary<string, object> { ["Invoices"] = new object[] { members } };
        _ = await SendAsync(HttpMethod.Post, "Invoices/" + SafeGuid(invoiceId) + "?unitdp=4", payload, idempotencyKey, ct);
    }

    /// <summary>Voids an invoice (<c>POST /Invoices/{InvoiceID}</c> with status <c>VOIDED</c>).</summary>
    /// <param name="invoiceId">The <c>InvoiceID</c>.</param>
    /// <param name="idempotencyKey">The idempotency key.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when Xero has voided it.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    public async Task VoidInvoiceAsync(string invoiceId, string idempotencyKey, CancellationToken ct)
    {
        var payload = new Dictionary<string, object>
        {
            ["Invoices"] = new object[]
            {
                new Dictionary<string, object> { ["InvoiceID"] = SafeGuid(invoiceId), ["Status"] = "VOIDED" },
            },
        };
        _ = await SendAsync(HttpMethod.Post, "Invoices/" + SafeGuid(invoiceId), payload, idempotencyKey, ct);
    }

    /// <summary>Finds a live credit note by its <c>CreditNoteNumber</c>.</summary>
    /// <param name="creditNoteNumber">The number; letters, digits and dashes only.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The <c>CreditNoteID</c>, or <see langword="null"/> when none is live.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    public async Task<string?> FindCreditNoteAsync(string creditNoteNumber, CancellationToken ct)
    {
        var path = "CreditNotes?where=" + Uri.EscapeDataString($"CreditNoteNumber==\"{SafeNumber(creditNoteNumber)}\"");
        var body = await SendAsync(HttpMethod.Get, path, null, null, ct);
        return AccountingReplyReader.ReadFirstLiveId(body, "CreditNotes", "CreditNoteID");
    }

    /// <summary>Creates an authorised sales credit note (<c>PUT /CreditNotes</c>).</summary>
    /// <param name="draft">The credit note.</param>
    /// <param name="idempotencyKey">The idempotency key.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The <c>CreditNoteID</c>.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    public async Task<string> CreateCreditNoteAsync(SalesDocumentDraft draft, string idempotencyKey, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var payload = new Dictionary<string, object>
        {
            ["CreditNotes"] = new object[] { DocumentPayload(draft, "ACCRECCREDIT", "CreditNoteNumber") },
        };
        var body = await SendAsync(HttpMethod.Put, "CreditNotes?unitdp=4", payload, idempotencyKey, ct);
        return AccountingReplyReader.ReadFirstLiveId(body, "CreditNotes", "CreditNoteID")
            ?? throw new XeroApiException(XeroFault.UnreadableReply);
    }

    /// <summary>Voids a credit note (<c>POST /CreditNotes/{CreditNoteID}</c> with status <c>VOIDED</c>).</summary>
    /// <param name="creditNoteId">The <c>CreditNoteID</c>.</param>
    /// <param name="idempotencyKey">The idempotency key.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when Xero has voided it.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    public async Task VoidCreditNoteAsync(string creditNoteId, string idempotencyKey, CancellationToken ct)
    {
        var payload = new Dictionary<string, object>
        {
            ["CreditNotes"] = new object[]
            {
                new Dictionary<string, object> { ["CreditNoteID"] = SafeGuid(creditNoteId), ["Status"] = "VOIDED" },
            },
        };
        _ = await SendAsync(HttpMethod.Post, "CreditNotes/" + SafeGuid(creditNoteId), payload, idempotencyKey, ct);
    }

    /// <summary>Records a payment of an invoice, or a cash refund of a credit note (<c>PUT /Payments</c>).</summary>
    /// <param name="draft">The payment.</param>
    /// <param name="idempotencyKey">The idempotency key.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The <c>PaymentID</c>.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    public async Task<string> CreatePaymentAsync(PaymentDraft draft, string idempotencyKey, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var payment = new Dictionary<string, object>
        {
            [draft.IsRefund ? "CreditNote" : "Invoice"] = new Dictionary<string, object>
            {
                [draft.IsRefund ? "CreditNoteID" : "InvoiceID"] = SafeGuid(draft.DocumentId),
            },
            ["Account"] = new Dictionary<string, object> { ["Code"] = draft.BankAccountCode },
            ["Date"] = FormatDate(draft.Date),
            ["Amount"] = draft.Amount,
            ["Reference"] = draft.Reference,
        };
        var payload = new Dictionary<string, object> { ["Payments"] = new object[] { payment } };
        var body = await SendAsync(HttpMethod.Put, "Payments", payload, idempotencyKey, ct);
        return AccountingReplyReader.ReadFirstId(body, "Payments", "PaymentID")
            ?? throw new XeroApiException(XeroFault.UnreadableReply);
    }

    /// <summary>Deletes a payment (<c>POST /Payments/{PaymentID}</c> with status <c>DELETED</c>), which is how Xero takes one back.</summary>
    /// <param name="paymentId">The <c>PaymentID</c>.</param>
    /// <param name="idempotencyKey">The idempotency key.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when Xero has deleted it.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    public async Task DeletePaymentAsync(string paymentId, string idempotencyKey, CancellationToken ct)
    {
        var payload = new Dictionary<string, object> { ["Status"] = "DELETED" };
        _ = await SendAsync(HttpMethod.Post, "Payments/" + SafeGuid(paymentId), payload, idempotencyKey, ct);
    }

    /// <summary>Builds the members of a contact.</summary>
    /// <param name="contact">The contact.</param>
    /// <returns>The members; absent values are left out.</returns>
    private static Dictionary<string, object> ContactPayload(ContactDraft contact)
    {
        var members = new Dictionary<string, object>
        {
            ["Name"] = contact.Name,
            ["ContactNumber"] = SafeNumber(contact.ContactNumber),
        };
        AddIfPresent(members, "EmailAddress", contact.Email);
        AddIfPresent(members, "TaxNumber", contact.TaxNumber);
        if (contact.Address is { } address)
        {
            var parts = new Dictionary<string, object> { ["AddressType"] = "STREET" };
            AddIfPresent(parts, "AddressLine1", address.Line1);
            AddIfPresent(parts, "AddressLine2", address.Line2);
            AddIfPresent(parts, "City", address.City);
            AddIfPresent(parts, "Region", address.Region);
            AddIfPresent(parts, "PostalCode", address.PostalCode);
            AddIfPresent(parts, "Country", address.Country);
            members["Addresses"] = new object[] { parts };
        }

        return members;
    }

    /// <summary>Adds a member when it has a value.</summary>
    /// <param name="members">The members.</param>
    /// <param name="name">The member name.</param>
    /// <param name="value">The value, or <see langword="null"/>.</param>
    private static void AddIfPresent(Dictionary<string, object> members, string name, string? value)
    {
        if (value is not null)
        {
            members[name] = value;
        }
    }

    /// <summary>Builds the members of an invoice.</summary>
    /// <param name="draft">The invoice.</param>
    /// <returns>The members.</returns>
    private static Dictionary<string, object> InvoicePayload(SalesDocumentDraft draft)
    {
        var invoice = DocumentPayload(draft, "ACCREC", "InvoiceNumber");
        if (draft.DueDate is { } due)
        {
            invoice["DueDate"] = FormatDate(due);
        }

        return invoice;
    }

    /// <summary>Builds the members an invoice and a credit note share.</summary>
    /// <param name="draft">The document.</param>
    /// <param name="type">The Xero type.</param>
    /// <param name="numberName">The number member.</param>
    /// <returns>The members.</returns>
    private static Dictionary<string, object> DocumentPayload(SalesDocumentDraft draft, string type, string numberName)
    {
        return new Dictionary<string, object>
        {
            ["Type"] = type,
            ["Contact"] = new Dictionary<string, object> { ["ContactID"] = draft.ContactId },
            [numberName] = SafeNumber(draft.Number),
            ["Reference"] = draft.Reference,
            ["Date"] = FormatDate(draft.Date),
            ["CurrencyCode"] = draft.Currency,
            ["Status"] = "AUTHORISED",
            ["LineAmountTypes"] = draft.LineAmounts == LineAmountMode.Inclusive ? "Inclusive" : "Exclusive",
            ["LineItems"] = draft.Lines.Select(LinePayload).ToArray(),
        };
    }

    /// <summary>Builds the members of a line.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The members.</returns>
    private static Dictionary<string, object> LinePayload(LineDraft line)
    {
        var members = new Dictionary<string, object>
        {
            ["Description"] = line.Description,
            ["Quantity"] = line.Quantity,
            ["UnitAmount"] = line.UnitAmount,
            ["AccountCode"] = line.AccountCode,
            ["TaxType"] = line.TaxType,
            ["TaxAmount"] = line.TaxAmount,
        };
        if (line.DiscountRate > 0)
        {
            members["DiscountRate"] = line.DiscountRate;
        }

        return members;
    }

    /// <summary>Formats a date the way the Accounting API accepts it.</summary>
    /// <param name="date">The date.</param>
    /// <returns>The <c>yyyy-MM-dd</c> text.</returns>
    private static string FormatDate(DateOnly date)
    {
        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>Checks a document or contact number before it goes into a query or a body.</summary>
    /// <param name="number">The number.</param>
    /// <returns>The number.</returns>
    /// <exception cref="ArgumentException">Thrown when it holds anything but letters, digits and dashes.</exception>
    private static string SafeNumber(string number)
    {
        if (string.IsNullOrEmpty(number) || number.Length > 50 || !number.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            throw new ArgumentException("A document number holds letters, digits and dashes only.", nameof(number));
        }

        return number;
    }

    /// <summary>Checks an id before it goes into a path or a body.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The id.</returns>
    /// <exception cref="ArgumentException">Thrown when it is not a GUID.</exception>
    private static string SafeGuid(string id)
    {
        return Guid.TryParseExact(id, "D", out _) ? id : throw new ArgumentException("A Xero id is a GUID.", nameof(id));
    }

    /// <summary>Sends one call, refreshing the token once on a 401.</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The path and query below the Accounting base path.</param>
    /// <param name="payload">The JSON body, or <see langword="null"/>.</param>
    /// <param name="idempotencyKey">The idempotency key of a write, or <see langword="null"/> for a read.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The body of a 2xx answer.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails.</exception>
    private async Task<ReadOnlyMemory<byte>> SendAsync(
        HttpMethod method, string path, object? payload, string? idempotencyKey, CancellationToken ct)
    {
        if (idempotencyKey is not null && (idempotencyKey.Length is 0 or > MaxIdempotencyKeyLength))
        {
            throw new ArgumentException("An idempotency key is 1 to 128 characters.", nameof(idempotencyKey));
        }

        var grant = await _tokens.GetAsync(ct) ?? throw new XeroApiException(XeroFault.NotConnected);
        var json = payload is null ? null : JsonSerializer.Serialize(payload);
        var response = await SendOnceAsync(method, path, json, idempotencyKey, grant, ct);
        if (response.Status == 401)
        {
            grant = await _tokens.RefreshAfterRefusalAsync(grant.AccessToken, ct)
                ?? throw new XeroApiException(XeroFault.NotConnected);
            response = await SendOnceAsync(method, path, json, idempotencyKey, grant, ct);
        }

        if (response.Status is >= 200 and < 300)
        {
            return response.Body;
        }

        var fault = XeroHttp.FaultOf(response.Status);
        throw new XeroApiException(
            fault,
            fault == XeroFault.Rejected ? AccountingReplyReader.ReadValidationMessage(response.Body) : null,
            fault == XeroFault.RateLimited ? response.RetryAfter ?? XeroRateGate.DefaultPause : null);
    }

    /// <summary>Builds and sends one request.</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The path and query below the Accounting base path.</param>
    /// <param name="json">The JSON body, or <see langword="null"/>.</param>
    /// <param name="idempotencyKey">The idempotency key, or <see langword="null"/>.</param>
    /// <param name="grant">The token and tenant.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="XeroApiException">Thrown when no usable answer arrives.</exception>
    private async Task<VendorResponse> SendOnceAsync(
        HttpMethod method, string path, string? json, string? idempotencyKey, AccessGrant grant, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri(_apiOrigin, BasePath + path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", grant.AccessToken);
        request.Headers.TryAddWithoutValidation(TenantHeader, grant.TenantId);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(JsonMediaType));
        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation(IdempotencyHeader, idempotencyKey);
        }

        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, JsonMediaType);
        }

        using var slot = await _gate.EnterAsync(ct);
        var response = await _http.SendAsync(request, _apiOrigin, ct);
        _gate.Observe(response);
        return response;
    }
}
