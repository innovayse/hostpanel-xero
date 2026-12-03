using System.Net;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

/// <summary>
/// Xero answers taken from the response examples of the official OpenAPI definitions
/// (github.com/XeroAPI/Xero-OpenAPI, <c>xero_accounting.yaml</c> and <c>xero-identity.yaml</c>), trimmed to the members
/// the plugin reads plus a few around them. Ids and amounts are the documented ones; where a member was changed to fit the
/// test (a type or status), the comment says so.
/// </summary>
internal static class XeroReplies
{
    /// <summary>The tenant id of the documented connections example.</summary>
    public const string TenantId = "fe79f7dd-b6d4-4a92-ba7b-538af6289c58";

    /// <summary>The contact id of the documented createContacts example.</summary>
    public const string ContactId = "8138a266-fb42-49b2-a104-014b7045753d";

    /// <summary>The invoice id of the documented createInvoices example.</summary>
    public const string InvoiceId = "ed255415-e141-4150-aab7-89c3bbbb851c";

    /// <summary>The payment id of the documented createPayments example.</summary>
    public const string PaymentId = "61ed71fc-01bf-4eb8-8419-8a18789ff45f";

    /// <summary>The credit note id of the documented createCreditNotes example.</summary>
    public const string CreditNoteId = "f9256f04-5a99-4680-acb9-6b4639cc439a";

    /// <summary>The access token a token answer carries.</summary>
    public const string NewAccessToken = "new-access-token-value";

    /// <summary>The rotated refresh token a token answer carries.</summary>
    public const string NewRefreshToken = "new-refresh-token-value";

    /// <summary>The <c>GET /connections</c> example of <c>xero-identity.yaml</c>.</summary>
    public const string Connections = """
        [ { "id": "7cb59f93-2964-421d-bb5e-a0f7a4572a44", "tenantId": "fe79f7dd-b6d4-4a92-ba7b-538af6289c58", "tenantName": "Demo Company (NZ)", "tenantType": "ORGANISATION", "createdDateUtc": "2019-12-07T18:46:19.5165400", "updatedDateUtc": "2019-12-07T18:46:19.5187840" } ]
        """;

    /// <summary>A token answer with the members of the <c>AccessToken</c> schema of <c>xero-identity.yaml</c>.</summary>
    public const string Token = """
        { "id_token": "id-token-value", "access_token": "new-access-token-value", "expires_in": 1800, "token_type": "Bearer", "refresh_token": "new-refresh-token-value" }
        """;

    /// <summary>The OAuth 2.0 error answer of a refused grant (RFC 6749 section 5.2).</summary>
    public const string InvalidGrant = """{ "error": "invalid_grant" }""";

    /// <summary>A search answer with no contact.</summary>
    public const string NoContacts = """{ "Id": "9e3a1f53-1c3e-4c4e-9f5e-2e7b4d0f6f10", "Status": "OK", "ProviderName": "Provider Name Example", "Contacts": [] }""";

    /// <summary>The createContacts example, trimmed.</summary>
    public const string ContactCreated = """
        { "Id": "e997d6d7-6dad-4458-beb8-d9c1bf7f2edf", "Status": "OK", "ProviderName": "Provider Name Example", "DateTimeUTC": "/Date(1551399321121)/",
          "Contacts": [ { "ContactID": "8138a266-fb42-49b2-a104-014b7045753d", "ContactNumber": "SB2", "AccountNumber": "1234567", "ContactStatus": "ACTIVE", "Name": "Acme Parts Co.", "HasValidationErrors": false } ] }
        """;

    /// <summary>A search answer with no invoice.</summary>
    public const string NoInvoices = """{ "Id": "0b0a5d5c-3c1e-4bd3-a0a4-58e1d62cd7a5", "Status": "OK", "ProviderName": "Provider Name Example", "Invoices": [] }""";

    /// <summary>The createInvoices example, trimmed (AmountDue 40.00, Status set to AUTHORISED as the plugin creates it).</summary>
    public const string InvoiceCreated = """
        { "Id": "ccece84a-075c-4fcd-9073-149d4f7a91cf", "Status": "OK", "ProviderName": "Provider Name Example", "DateTimeUTC": "/Date(1552327126164)/",
          "Invoices": [ { "Type": "ACCREC", "InvoiceID": "ed255415-e141-4150-aab7-89c3bbbb851c", "InvoiceNumber": "INV-0007", "Reference": "Website Design", "AmountDue": 40.00, "AmountPaid": 0.00, "Status": "AUTHORISED", "CurrencyCode": "USD", "HasErrors": false } ] }
        """;

    /// <summary>The same invoice as a search finds it after its payment (AmountDue 0).</summary>
    public const string InvoicePaid = """
        { "Id": "ccece84a-075c-4fcd-9073-149d4f7a91cf", "Status": "OK", "ProviderName": "Provider Name Example",
          "Invoices": [ { "Type": "ACCREC", "InvoiceID": "ed255415-e141-4150-aab7-89c3bbbb851c", "InvoiceNumber": "HP-1001", "AmountDue": 0.00, "AmountPaid": 40.00, "Status": "PAID" } ] }
        """;

    /// <summary>The createPayments example, trimmed.</summary>
    public const string PaymentCreated = """
        { "Id": "83b5715a-6a77-4c16-b5b8-2da08b5fde44", "Status": "OK", "ProviderName": "Provider Name Example", "DateTimeUTC": "/Date(1552432238716)/",
          "Payments": [ { "PaymentID": "61ed71fc-01bf-4eb8-8419-8a18789ff45f", "Date": "/Date(1552348800000+0000)/", "BankAmount": 1.00, "Amount": 1.00, "CurrencyRate": 1.000000, "PaymentType": "ACCRECPAYMENT", "Status": "AUTHORISED", "HasAccount": true, "IsReconciled": false } ] }
        """;

    /// <summary>The answer of a write whose body the plugin does not read (an update, a void, a payment deletion).</summary>
    public const string Updated = """{ "Id": "4d6e8c3a-5e0b-4a0e-8f41-6f3b9b1c2a77", "Status": "OK", "ProviderName": "Provider Name Example" }""";

    /// <summary>A search answer with no credit note.</summary>
    public const string NoCreditNotes = """{ "Id": "5c1f2d6e-77a1-4a36-9a43-0f2b4b0c4c10", "Status": "OK", "ProviderName": "Provider Name Example", "CreditNotes": [] }""";

    /// <summary>The createCreditNotes example, trimmed (Type set to ACCRECCREDIT and Status to AUTHORISED as the plugin creates it).</summary>
    public const string CreditNoteCreated = """
        { "Id": "c3f4d2b4-1c2a-4f39-9f3e-6c0f5f4b8e21", "Status": "OK", "ProviderName": "Provider Name Example",
          "CreditNotes": [ { "CreditNoteID": "f9256f04-5a99-4680-acb9-6b4639cc439a", "CreditNoteNumber": "", "Type": "ACCRECCREDIT", "RemainingCredit": 46.00, "Status": "AUTHORISED", "HasErrors": false } ] }
        """;

    /// <summary>The 400 ValidationException example of updateOrCreateContacts, trimmed.</summary>
    public const string ValidationError = """
        { "ErrorNumber": 10, "Type": "ValidationException", "Message": "A validation exception occurred",
          "Elements": [ { "ContactID": "00000000-0000-0000-0000-000000000000", "Name": "Buzz Lightyear", "HasValidationErrors": true,
            "ValidationErrors": [ { "Message": "The contact name Buzz Lightyear is already assigned to another contact. The contact name must be unique across all active contacts." } ] } ] }
        """;

    /// <summary>A 401 answer; the plugin reads only its status (the body shape is not documented in the OpenAPI definition).</summary>
    public static StubReply Unauthorized => new(HttpStatusCode.Unauthorized, """{ "Title": "Unauthorized", "Status": 401 }""");

    /// <summary>A 503 answer of a Xero outage; the plugin reads only its status.</summary>
    public static StubReply Unavailable => new(HttpStatusCode.ServiceUnavailable, string.Empty, "text/plain");

    /// <summary>A 400 validation answer.</summary>
    public static StubReply Rejected => new(HttpStatusCode.BadRequest, ValidationError);
}
