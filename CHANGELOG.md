# Changelog

## [1.0.2] - 2026-12-04

- `plugin.json` names `documentationUrl` (the README) and `supportUrl` (the issue tracker) of the public repository,
  so the marketplace page links to the documentation and to support.

## [1.0.1]

- The credit note page id is now `credit-note`: the marketplace accepts only lowercase page ids, so 1.0.0 was refused
  with `PageIdInvalid`.

## [1.0.0]

- Rate limits: at most five calls at once; a 429 (`Retry-After`) or `X-MinLimit-Remaining: 0` pauses all calls, the
  record stays queued. A refused client secret no longer drops the connection (only `invalid_grant` does), the refresh is
  serialised across host processes, and ids put into a request path are checked as GUIDs.
- First version: connects one Xero organisation through OAuth 2.0 (refresh token rotated and stored encrypted) and keeps
  it in step with the panel's billing documents through the SDK's accounting sync (`Hostpanel.Sdk` 3.19.0, capability
  `accountingSync`; plugin type `App`).
  - Every issued invoice is posted with its real lines (quantity, unit price, discount, tax of each line), the contact
    built from the billing party (name, e-mail, tax number, address; created and updated), each payment with its own
    amount and date, each payment reversal, each refund with its own id, amount and date (credit note and cash refund),
    credit notes, and voiding of invoices and credit notes.
  - `LineAmountTypes` follows the document. The Xero tax type of a line comes from the operator's tax map (name, rate,
    jurisdiction); a line whose taxes are not mapped stops the document with the taxes named and posts nothing.
  - Every write carries an `Idempotency-Key` built from panel ids; `BillingDocument.Version` keeps a late event or a
    backfill page from overwriting a newer state.
  - Admin pages for the sync state of an invoice and of a credit note, and a backfill that reads the existing documents
    page by page through `IPluginHostBillingDocumentsApi` with a saved checkpoint. Webhooks verified with `x-xero-signature`.
  - Removed from the earlier Fulfilment draft: the `IFulfilmentPlugin` implementation, the per-currency tax type, the
    `lineAmounts` setting, the "pay the open amount" shortcut, the refund key built from time and amount, the
    `Hostpanel client {id}` contact name and the manual retry route (the host redelivery and the backfill replace it).
