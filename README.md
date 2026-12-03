# Xero accounting sync for Hostpanel

A signed Hostpanel plugin (issue innovayse/hostpanel#1132) that posts the panel's invoices, their payments, refunds and
credit notes to one Xero organisation. The sync is one way: it never changes panel data. It is built on the public
`Hostpanel.Sdk` 3.19.0 package and lives in its own
repository; it is not added to the host.

- Plugin type `App` with the `endpoints` and `accountingSync` capabilities. It implements `IAccountingSyncPlugin`
  (the host's billing document outbox), `IPluginEndpoints` and `IPluginStatus`. It no longer implements
  `IFulfilmentPlugin`: fulfilment only ever delivered paid invoices with a digital line, and the accounting sync covers
  every issued invoice, so the type was changed from `Fulfilment` to `App`, the type the SDK documents for a plugin that
  answers requests and adds pages.
- Entry point `Innovayse.Hostpanel.Plugins.Xero.XeroPlugin`, manifest [`plugin.json`](plugin.json), views in [`views/`](views).
- Operator guide (OAuth app setup, account and tax mapping, backfill): [`docs/operator.md`](docs/operator.md).

## How it works

Every event carries the whole `BillingDocument`, so the plugin never asks the host for anything else. For each event it
brings Xero in line with the document: contact, document, each payment and reversal, each refund. What an event kind
adds is only what it is about:

| Panel event (`BillingDocumentEventKind`) | Xero |
|---|---|
| `InvoiceIssued`, `InvoiceUpdated` | contact found by `ContactNumber` `HP-C{clientId}` or created, then updated when the billing party changed; `ACCREC` invoice `HP-{invoiceId}` (found by number, else created, `AUTHORISED`; written over when its lines or dates changed). `Reference` is the number the client sees |
| `InvoicePaid`, `PaymentRecorded` | one payment per `BillingPayment` against the mapped bank account, with its own amount and date, keyed by `PaymentId` |
| `PaymentReversed` | the payment of that amount is deleted (`POST /Payments/{id}` with `Status: DELETED`); see the open point on reversals |
| `Refunded` | one cash refund per `BillingRefund`, with its own amount and date, keyed by `RefundId`. With a panel credit note (`CreditNoteId`) it is paid against that credit note once the credit note is in Xero; without one an `ACCRECCREDIT` credit note `HP-{invoiceId}-R{refundId}` is made first |
| `InvoiceVoided` | the invoice is voided (an invoice Xero never held is not created to be voided) |
| `CreditNoteIssued` | `ACCRECCREDIT` credit note `HP-CN{creditNoteId}` with the credit note's own lines |
| `CreditNoteVoided` | the credit note is voided |
| any other kind, or a document of the other kind | acknowledged and ignored (the SDK says a plugin ignores a value it does not know) |

- **Lines and tax.** Quantity, unit price (`unitdp=4`), discount (`DiscountRate`) and the tax amount of each line come
  from the document, so totals match the panel. `LineAmountTypes` is `Inclusive` or `Exclusive` from
  `Document.TaxInclusive`. The Xero tax type of a line comes from the operator's **tax map**, keyed by the line's taxes
  (name, rate, jurisdiction, all of them for a line with several). There is no default and no per-currency fallback: a
  line whose taxes are not mapped stops the whole document before anything is sent, with `taxNotMapped` and the taxes
  named (for example `VAT 19% DE`). A line without tax uses `NONE`.
- **Contact.** Built from the `BillingParty`: name (`{display name} ({HP-C42})`, so two clients of the same name stay two
  contacts in Xero, where names are unique), billing e-mail, tax number and billing address. Only what the SDK shares is
  sent (no phone number, note or payment method). The plugin keeps a SHA-256 fingerprint of what it last wrote, so an
  unchanged client is not written again; a changed one is updated.
- **Stale versions.** `BillingDocument.Version` of the last applied state is stored per document. An event or a backfill
  page with a lower version is acknowledged and writes nothing, so a late event or a page read while events arrive never
  overwrites a newer state. The invoice itself is written only when its content (a fingerprint of the Xero draft)
  changed, so a payment never rewrites a paid invoice, which Xero may refuse.
- **Idempotency.** The host delivers at least once and a thrown exception is a retry. The plugin is idempotent without
  reading `IdempotencyKey`: the written version, the per-payment and per-refund entries (keyed by `PaymentId` and
  `RefundId`) and the Xero id of every step are stored as soon as the step succeeds, and every Xero write sends
  `Idempotency-Key: hostpanel-xero-v1:<step>` built only from panel ids (and the version, for an invoice rewrite). Before
  every create the document is looked up by its number, so a retry never makes a second invoice or credit note. The host
  key is logged with ignored events only.
- **Failing safely.** When Xero cannot be reached (transport, timeout, 429, 5xx) the record stays `queued`, nothing is
  reported as synced, and the event throws `XeroSyncPendingException` so the host redelivers it with back-off. A document
  Xero refuses, an unmapped currency or tax, a missing connection, or a refund waiting for its credit note is retried the
  same way and shown with its reason; fixing the mapping or the connection is enough, the host redelivers. Only errors no
  retry can change (`currencyMismatch`, `reversalUnmatched`, `refundNotAllocatable`) are acknowledged and kept on the
  record as `failed`.
- **Ordering.** The host delivers the events of one document in order, so a stuck document holds back only itself. A
  refund of a panel credit note waits (`creditNotePending`) for that credit note's own events, which may arrive later.
- **Admin pages.** `/invoices/{invoiceId}` and `/credit-notes/{creditNoteId}` show the state, last error and its detail,
  attempts, Xero id, written version, payments, unmatched reversals and refunds. `/backfill` runs the backfill. The *Xero*
  menu opens the connection page (connect / disconnect). There is no manual retry button: the host's redelivery and the
  backfill are the retry paths.
- **Backfill.** `POST /backfill/run` (admin area only, needs `call.Host is IPluginHostBillingDocumentsApi`) reads one page
  of 20 documents, applies each like an event and saves the host cursor, phase and counts in the plugin store, so it
  continues after any interruption. Credit notes are read first (a refund waits for its credit note), then invoices.
  `POST /backfill/restart[?since=<ISO 8601>]` starts over, optionally only with documents changed since a moment; finished
  documents are skipped by version. A host without the API answers 501, a host that refuses answers 403.
- **OAuth.** `POST /connection/authorize` answers the authorize address with a random single-use `state` (only its
  SHA-256 is stored, 10 minutes). The callback `GET /oauth/callback` consumes the state, exchanges the code (client id and
  secret in HTTP Basic), reads `GET /connections` and keeps the configured tenant or the only organisation. Access
  tokens are refreshed 2 minutes before expiry and once after a 401; the rotated refresh token is stored before it is
  used. A refused refresh token drops the connection (status *Degraded*, documents `failed: notConnected`).
- **Secrets and personal data.** Tokens are encrypted with AES-256-GCM under the `tokenKey` setting before they reach the
  plugin store (the store is not documented as encrypted). Settings and token records mark secrets with `[SecretMember]`.
  No token, secret, code or address is written to a log line, an exception message or a reply. The plugin store holds
  amounts, ids, versions, error codes and one fingerprint per contact, never a name, e-mail, address or tax number; the
  `BillingParty` is read, sent to Xero and dropped. Calls go only to the Xero origins through the host transport;
  redirects are refused and the answer origin is checked (`PluginHttp`).
- **Webhooks.** `POST /webhooks` checks `x-xero-signature` (base64 HMAC-SHA256 of the raw body with the webhook key,
  constant-time compare) and answers 200 with an empty body. The events are acknowledged only; the sync is one way.

## Verified against vendor documentation

The Xero developer site renders client side and could not be fetched, so the shapes were taken from Xero's official
OpenAPI definitions at github.com/XeroAPI/Xero-OpenAPI (`xero_accounting.yaml`, `xero-identity.yaml`):

- authorize `https://login.xero.com/identity/connect/authorize`, token `https://identity.xero.com/connect/token`,
  `GET https://api.xero.com/connections` and its response example, token response members (`access_token`,
  `refresh_token`, `expires_in`, `token_type`, `id_token`);
- scopes `accounting.contacts`, `accounting.transactions` per operation;
- `Idempotency-Key` header, "128 character max", on the create operations;
- `xero-tenant-id` header; `PUT /Contacts`, `GET /Contacts?where=`, `PUT|GET /Invoices` (`InvoiceNumbers`, `unitdp`),
  `PUT|GET /CreditNotes` (`where`), `PUT /Payments` with `Invoice` or `CreditNote`; `LineAmountTypes`
  `Exclusive|Inclusive|NoTax`; account `Code` max length 10; the 400 `ValidationException` shape. Test reply bodies are
  the documented examples, trimmed (see `tests/.../Support/XeroReplies.cs`).

## Not verified / open points

This change was written without access to the Xero developer documentation or to a build, and nothing was built or run.

- **New Xero calls, not checked against the OpenAPI file in this change** (the plugin follows the operations as the
  author remembers them; check each in `xero_accounting.yaml` before release): `POST /Contacts` with a `ContactID` to
  update a contact; `POST /Invoices/{InvoiceID}` to rewrite lines and to set `Status: VOIDED`; `POST /CreditNotes/{CreditNoteID}`
  with `Status: VOIDED`; `POST /Payments/{PaymentID}` with a bare `{ "Status": "DELETED" }` body (the `PaymentDelete`
  schema) to take a payment back; the `LineItem` members `DiscountRate` and `TaxAmount` (the latter is the documented
  override of the calculated tax); `Addresses[].Country` accepting the ISO alpha-2 code the panel holds (Xero shows
  country names); whether `Idempotency-Key` is honoured on these `POST` operations.
- **Editing an invoice that has payments.** Xero may refuse to rewrite lines of a paid invoice. The plugin rewrites an
  invoice only when its own content changed, and a refusal shows as `vendorRejected` with Xero's text.
- **A lost answer to a payment outside Xero's idempotency window** could record the payment twice, or be refused by Xero
  as an overpayment. The old "pay the open amount" shortcut that hid this was removed; Xero's idempotency window is not
  documented in the OpenAPI file, and the plugin does not look payments up (it would need `GET /Payments` filtering).
- **Webhook signature and intent to receive** follow the issue text and Xero's well-known rule (HMAC-SHA256, base64,
  `x-xero-signature`); the webhooks pages could not be fetched. Xero's intent-to-receive check expects **401** for a bad
  signature, but `PluginReply` refuses 401 and 407 (the host answers them), so the plugin answers **403**. Xero's check
  will likely fail until the SDK allows a callback to answer 401 — this needs an SDK change agreed in the issue.
- **Error body of a 401** and the `offline_access` scope are standard OAuth/Xero usage but not in the OpenAPI files. Xero
  has announced granular scopes for new apps; if the app is refused `accounting.transactions`, `OAuthScopes.Requested`
  must change.
- **`IPanelTransport` for an `App` plugin**: the constructor asks for it as other plugins do; confirm the host provides it
  to an app plugin.

## Release blockers

- `minHostVersion` is `0.12.0`, the first host release that ships SDK 3.19.0 and the accounting sync.
- Nothing in this folder has been compiled or tested (no build, restore or test run was allowed).

## SDK gaps (still open; gaps 1 to 3 of the Fulfilment draft are resolved by 3.19.0)

Resolved by `IAccountingSyncPlugin`: unpaid invoices and invoices without a digital line were not posted (every issued
invoice is now); the contact was named `Hostpanel client {id}` and never updated (it now has name, e-mail, tax number
and address, and is updated); the tax rate per line was not in the context (the mapping is per line tax now, and the
tax amount of each line is sent); a refund carried no id (it is keyed by `RefundId`, with its own amount and date).

1. **Client created/changed events do not exist.** The contact is created and updated only when a billing document
   event for that client arrives, so a client changed in the panel shows in Xero after its next invoice event or after a
   backfill. Needed: a client lifecycle event, or a contact refresh on the backfill.
2. **A payment reversal names no payment.** `BillingPayment` has `IsReversal` but no link to the payment it takes back.
   The plugin deletes the Xero payment only when exactly one recorded payment has the reversal's amount; with none or
   several it records the reversal as `reversalUnmatched` (failed, not retried) for the administrator to correct in
   Xero. Needed: the id of the reversed payment on `BillingPayment`.
3. **A refund without a credit note has no tax breakdown.** Its amount is split over the invoice lines in proportion to
   what each cost (tax included), each part with its line's tax type and share of tax. Needed: the tax of a refund, or a
   credit note for every refund.
4. **Fees, credit applied and payment methods are not posted.** `BillingPayment.Fees` is ignored, `CreditApplied` on an
   invoice is posted only if it also appears as a payment, and every payment goes to the bank account mapped for its
   currency whatever its `Method` (an account-credit payment is not a bank movement). Needed: a ledger account per
   method, or a rule for credit.
5. **`NetAmount` of a tax-inclusive document** is documented as "after discount and before tax", while the totals of an
   inclusive document read as if prices include tax. The plugin sends `UnitPrice`, `Quantity` and `DiscountPercent`
   (what the client sees) and the line's tax amount, and uses `NetAmount` nowhere. Confirm with the SDK authors.
6. **Callbacks cannot answer 401** (see above).
7. **No callback base URL for non-payment plugins**: the operator enters the redirect URI.
8. **Plugin store quota (1000 keys)**: one key per synced invoice and per credit note, one per client contact, one for the
   backfill, plus tokens and OAuth states. Large panels need retention or a larger quota.
9. **Several host processes**: per-document claims and the token refresh use `IPluginStoreAdvanced.SetIfAbsentAsync`
   (a 45 second lease), so two processes never spend the same refresh token; the loser waits and uses the tokens the
   winner stored. On a host store without `IPluginStoreAdvanced` the refresh is serialised per process only. The
   backfill lock is per process, and so is the rate limit pause (a 429 pauses this process; another process learns it
   from its own 429).

## Brand assets

The plugin icon, the cover and the screenshots show the official Xero logo, unaltered: the Xero wordmark logo (Midnight, SVG) from the logo download Xero offers on its media page (`https://www.xero.com/us/media/downloads/`), which links to Xero's brand library at `https://brandfolder.com/s/sv3tg7pcr55k8bv8jgggxtxn`. The icon is that file with only `role="img"` and a `<title>` added to the root. The design sources in `design/` use its shapes character for character inside a group (`id="logo"`) whose `transform` only sets position and size, and the cover and the screenshots are rendered from them at 1600 by 1000 (the screenshots are mockups of this plugin's own screens). `BrandAssetsTests` pins the logo. The Xero names and logos belong to their owners and are used here only to identify the service this plugin connects to; they are not licensed under this repository's license.

## Build and test

Not built or run in this change (the task forbade running any build or test). To do so, with SDK 3.19.0 restored:

```
dotnet test tests/Innovayse.Hostpanel.Plugins.Xero.Tests
```

The tests use a real Kestrel `StubHttpServer` for both Xero origins and a fake host API for backfill pages. They cover the
routing of every event kind, the first sync of an invoice from a document (lines, discount, tax, inclusive and exclusive
amounts, contact fields), repeated and stale events, partial payments with their own amounts and dates, payment
reversals (matched, unmatched), refunds with their own id, amount and date (with and without a panel credit note, split
over lines), credit notes, per-line tax mapping and an unmapped tax, the backfill (paging, checkpoint after a restart,
stale pages, `since`, refusal), an expired token that is refreshed and rotated, a 401 retry, a refused refresh token, a
vendor outage, a vendor validation error, the OAuth state rules, the webhook signature, the token encryption and the
settings.
