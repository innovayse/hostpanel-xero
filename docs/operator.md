# Xero plugin: operator guide

## 1. Create the Xero app

1. Sign in at developer.xero.com, open *My Apps* and choose *New app*.
2. Integration type: **Web app** (authorization code flow).
3. Redirect URI: the public address of this plugin's `GET /oauth/callback` callback route on your panel, for example
   `https://panel.example.com/<plugin callback base>/oauth/callback`. It must be `https` and must equal the
   **Redirect URI** setting exactly.
4. Save, then copy the **Client id** and generate a **Client secret**.
5. Optional, webhooks: under *Webhooks* subscribe the delivery URL `.../webhooks` of this plugin and copy the
   **Webhooks key**. The plugin only verifies and acknowledges deliveries; see the README about the intent-to-receive
   check, which needs an SDK change before Xero will accept the subscription.

The plugin asks for the scopes `offline_access accounting.contacts accounting.transactions`.

## 2. Fill in the plugin settings

| Setting | Value |
|---|---|
| Client id | from the Xero app |
| Client secret | from the Xero app (stored encrypted by the host) |
| Redirect URI | the address registered on the app |
| Webhook key | the app's webhooks key (any random value if you do not use webhooks) |
| Token encryption key | 32 random bytes in base64, for example the output of `openssl rand -base64 32`. Changing it forgets the connection. |
| Xero tenant id | leave empty unless you authorise several organisations; then the tenant id of the one to use |
| Account mapping | see section 3 |
| Tax mapping | see section 4 |

Whether the panel's prices include tax is no longer a setting: every document says so itself.

## 3. Map currencies to accounts

One line per panel currency:

```
# currency  revenue account  bank account
USD sales=200 bank=090
NZD sales=200 bank=091
```

- `sales` is the code of the revenue account invoice and credit note lines are posted to.
- `bank` is the code of the bank account payments and refunds are recorded against. It must be a bank account in Xero
  that accepts payments in that currency (a foreign currency bank account needs multi-currency in Xero).

Codes are letters and digits, at most 10 characters. A line with a typo, an unknown part (the old `tax=` part is gone,
tax is mapped in section 4) or a repeated currency is refused when the settings are saved. Documents in a currency that
has no line are not posted: they show `failed: currencyNotMapped` until you add the line.

## 4. Map taxes to Xero tax types

The panel puts one or more taxes on every invoice line, each with a name, a rate and a jurisdiction. Tell the plugin which
Xero tax type each one is, one line per tax:

```
# XERO TAX TYPE = name|rate|jurisdiction
OUTPUT2 = VAT|20|GB
OUTPUT3 = Sales tax|7.25|US-CA
NONE = VAT|0|DE
OUTPUT5 = Levy|5|
OUTPUT4 = State tax|6|US-CA + City tax|1|US-CA
```

- The left side is the Xero tax type (upper case letters and digits; see *Accounting > Advanced > Tax rates* in Xero for
  your region's names, such as `OUTPUT`, `OUTPUT2`, `NONE`, `TAX001`).
- The right side is the tax exactly as the panel names it: the **name** (case does not matter), the **rate** in percent
  (`7.25` and `7.2500` are the same) and the **jurisdiction** (a country code, optionally with `-` and a region, in upper
  case; leave it empty for a tax the panel records without one). Find them on an invoice in the panel.
- A line that carries several taxes is mapped by **all** of them, joined with `+`, in any order; one entry per
  combination you use.
- A line without any tax needs no entry; it is posted with the Xero type `NONE`. A reverse-charged line carries a tax with
  a rate of zero: map it like any other (`NONE = VAT|0|DE`).
- There is no default. A document with a line whose taxes are not in the map is **not posted at all**; it shows
  `failed: taxNotMapped` and the taxes it could not map (for example `VAT 19% DE`). Add the line and save: the host
  redelivers the event and the document is posted, no other action needed.
- The plugin sends the tax amount the panel charged on each line, so the totals in Xero equal the panel's even if the
  rate of the Xero tax type differs a little; still, keep the Xero rate equal to the panel's.

## 5. Connect

Open the **Xero** menu, choose **Connect Xero**, sign in to Xero in the new tab and allow access to one organisation. The
tab shows "Xero is connected". The connection page then shows the organisation.

## 6. Load what existed before, and repair gaps

The plugin sees only what happens while it is enabled. To load the earlier invoices and credit notes, or to repair after
an outage or a disabled period:

1. Open **Xero backfill** in the menu.
2. Choose **Run next page**. Each run reads 20 documents, posts them, saves where it stopped and shows the counts. Repeat
   until the state reads **done**. Credit notes are read first, then invoices.
3. *In Xero* counts the documents that are complete. *Already newer in Xero* counts documents the plugin already holds
   in a newer state (nothing is written for them). *Waiting* are documents Xero could not take yet (an outage, a rate
   limit, a refund waiting for its credit note). *Need attention* are documents that stopped on something you must fix
   (a mapping, the connection, data Xero refused): open `/invoices/{id}` or `/credit-notes/{id}` for the reason.
4. After fixing the cause, choose **Start over**: finished documents are skipped, the rest are tried again. To look
   only at a recent period, call `POST /backfill/restart?since=2026-11-01T00:00:00Z` instead (UTC, ISO 8601).

The backfill needs a host that offers the billing documents API to this plugin and an enabled plugin: otherwise the page
answers that the host cannot serve it (501) or refuses (403). It continues after a restart of the host.

## 7. Day to day

- Each issued invoice is posted as `HP-{invoice id}`; its `Reference` in Xero is the number the client sees. Each payment
  is recorded with its own amount and date, each refund as credit note `HP-{invoice id}-R{refund id}` (or against the
  panel's own credit note `HP-CN{credit note id}`) with a cash refund. Contacts are named `{client name} (HP-C{client id})`
  with contact number `HP-C{client id}`; the plugin finds them by number and keeps name, e-mail, tax number and address
  in step with the panel whenever one of that client's documents is synced. Do not edit those fields in Xero: they are
  overwritten.
- Open `/invoices/{invoice id}` or `/credit-notes/{credit note id}` under the plugin's admin pages to see the sync state
  (`queued`, `synced`, `failed`), the last error with its detail, the version written, and how many payments and refunds
  reached Xero.
- `vendorUnavailable` and `creditNotePending` retry on their own. `vendorRejected`, `currencyNotMapped`, `taxNotMapped`
  and `notConnected` need you to fix the cause (Xero data, mapping, reconnect); the host then redelivers and posts the
  document. There is no retry button.
- `reversalUnmatched`: the panel took a payment back, and the plugin could not tell which Xero payment it was (the panel
  does not say, and several payments have that amount, or none). Nothing was deleted. Delete the right payment in Xero by
  hand. The invoice keeps showing `failed` with the count of reversals needing attention.
- `currencyMismatch` and `refundNotAllocatable` cannot be fixed by retrying; correct the documents in Xero by hand.
- A refund the panel issued no credit note for is posted with its amount split over the invoice lines in proportion to
  what they cost, each part with its line's tax type. Check the tax split of such refunds in Xero.
- Gateway fees and account credit are not posted (see the README).
- **Disconnect** forgets the tokens in the panel. Also remove the app connection in Xero (*Settings > Connected apps*)
  to revoke it there.
- Do not switch the connection to another organisation while documents are queued: their stored ids belong to the first.
