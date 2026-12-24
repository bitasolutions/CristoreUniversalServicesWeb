# M22 Payment intake (M-Pesa callback and pull, Family Bank, Equity Bank) — handoff (24 December 2026)

Part 2 of the M-Pesa automation design: `docs/superpowers/specs/2026-12-24-payment-intake-design.md`.
Plan: `docs/superpowers/plans/2026-12-24-payment-intake.md`.
Ported from the read-only `CristorePaymentIntegration` reference (C2B callback, pull, Family Bank and Equity Bank), rebuilt for one database per tenant.

## What changed

- **Payments arrive by themselves.** Safaricom and the banks post each payment to this app. It is stored in a new inbox table and then written into `mpesa_details`, the same table the M-Pesa screen and the desktop already read.
  - Each row is tagged `FromApi = 1`, user `api`, with the paybill/till in `Ho` and the account number the customer typed in `BillRefNumber`.
  - The transaction number stays unique: a payment that is sent twice is recorded once. The repeat shows as "skipped – Already recorded" in the automation log.
  - A background worker processes the inbox straight away and also every 15 seconds. A row that fails is retried after 1, 5, 15 and 60 minutes (5 attempts, about 80 minutes), then marked failed and logged.
  - A payment a user deleted on the M-Pesa screen is not brought back by pull or a repeat callback; the log shows "skipped – Deleted earlier".
- **One link per company.** Each company has its own secret link:
  `https://<your host>/api/pay/<company code>/<secret>/…`
  - Only a hash of the secret is stored. The full link is shown **once**, when generated.
  - Generating new links stops the old ones at once and signs Equity out.
  - A wrong company code or secret returns an empty 404.
- **Settings › Company settings › Payment links** (card and dialog, `settings.read` / `settings.write`):
  - **How customers pay**: Paybill (customers type an account number) or Buy Goods (till number, 5–10 digits).
  - **Pull**: also ask Safaricom every 5 minutes for the last hour's payments, in case a callback was missed.
    - It uses the Key / secret and Till no (or Head-office code) from the M-Pesa API card.
    - Each run writes one "pull" line in the automation log: "N new of M", or a failure reason.
  - **Equity Bank (optional)**: username, password (8–200 characters, stored hashed) and biller code. A blank username removes the Equity login.
  - **New links** (Admin only, as the design says; other users with settings.write see a note): asks for confirmation if links already exist, then shows four URLs with **Copy** buttons.
- **M-Pesa › Payments** has two new columns, **Account typed** and **Source** (API or SMS). The Excel export has them too.
- **Automation log** has two new kinds:
  - "intake": one line per payment — done, skipped or failed.
  - "pull": one line per pull run.

## Before you test

1. **Migration**: tenant **023_payment_intake.sql** is additive and guarded. It adds:
   - `mpesa_details`: Ho, FromApi, ProcessingDate, BillRefNumber, each only where missing.
   - `tblMpesaApiAuth`: IsPaybill, TillNumber, PullEnabled.
   - `company_details.PaymentLinkHash`.
   - `dbo.equity_api_auth` and `dbo.payment_inbox`.

   A tenant without those desktop tables (a brand-new tenant) skips their columns, as in 022.

   It is pending on the deployed databases and applies on the next **Development API restart**. Nothing was applied to live databases.
2. **Public HTTPS address.** Safaricom, Family Bank and Equity only call public `https://` addresses. The app must be reachable from the internet, for example through a reverse proxy, a tunnel or a hosted server. The link uses the address the browser used when you pressed **New links**, unless config `PaymentIntake:PublicBaseUrl` is set (for example `https://pay.yourcompany.co.ke`). Behind a reverse proxy or tunnel, set it, then generate the links.
   - Callbacks are limited to 600 a minute per company link and caller address (config `PaymentIntake:RatePerMinute`).
3. **Safaricom base URL for pull**: config `PaymentIntake:SafaricomBaseUrl`, default `https://api.safaricom.co.ke`.
   - The `Base URL` field on the M-Pesa API card is the old portal address and is not used for pull.
   - Background processing can be turned off with `PaymentIntake:BackgroundProcessing=false` and `PaymentIntake:BackgroundPull=false`. Both are off in the test environment.

## What to register

| Who | Register | Notes |
|-----|----------|-------|
| Safaricom (C2B, Daraja "Register URL") | **M-Pesa confirmation URL** and **M-Pesa validation URL** | Validation always accepts. The payment is recorded from the confirmation. |
| Safaricom pull | Ask Safaricom to enable the Pull API for the shortcode and register the shortcode with them | No URL is registered; the app calls Safaricom. Tick **Pull** in the dialog. |
| Family Bank | **Family Bank notification URL** | Same body as M-Pesa C2B. |
| Equity Bank | **Equity Bank base URL**, plus the username, password and biller code set in the dialog | Equity calls `…/equity/auth/login/v1`, then `…/equity/validation` and `…/equity/notification` with the Bearer token. Validation accepts unknown account numbers. |

## Manual test checklist (Development)

1. Restart the Development API; migration 023 applies.
2. Settings › Payment links › Edit → choose Paybill or Buy Goods → Save → **New links** → copy the confirmation URL. Keep it private; anyone with it can post payments.
3. Post a sample payment to that URL (this is test data; use a made-up transaction id):

   ```bash
   curl -s -X POST "<confirmation URL>" -H "Content-Type: application/json" \
     -d '{"TransID":"TST0000001","TransTime":"20261224103000","TransAmount":"150.00","BusinessShortCode":"123456","BillRefNumber":"K1","MSISDN":"254700000000","FirstName":"Test","LastName":"Payer"}'
   ```

   Expected: `{"ResultCode":0,"ResultDesc":"Accepted"}`.
4. Within about 15 seconds, M-Pesa › Payments shows `TST0000001`: Source **API**, Account typed **K1**, KSh 150.00, unmatched. Matching comes in the next part.
5. Settings › Automation log shows an "intake" line: done, "M-Pesa: KSh 150.00 from Test Payer".
6. Send the same request again. It is still accepted, but there is no second payment row and no new log line (the inbox already has it). To see the cross-source check, post the same body to the **Family Bank notification URL**: still one payment row, and the log shows "skipped – Already recorded".
7. Change one character of the secret in the URL. The reply is an empty 404 and nothing is recorded.
8. Optional, Equity:
   - POST `{"username":"…","password":"…"}` to `…/equity/auth/login/v1`. The reply contains a `token`.
   - POST to `…/equity/notification` with `Authorization: Bearer <token>` and an Equity body (`bankreference`, `billAmount`, `billNumber`, `phonenumber`, `debitcustname`, `transactionDate`). Expected reply: SUCCESS.
9. **New links** again. The old URL now returns 404.

## Verification

- Full backend suite: see the counts below. The new tests cover:
  - the migration;
  - payload rules (19);
  - endpoints;
  - inbox processing and duplicates;
  - Equity login and token, validation and notification;
  - pull (with a fake Safaricom);
  - payment-link settings;
  - the M-Pesa source/account fields and the Excel export.
- Strict TypeScript and the Angular development build passed.
- Headless Edge check at 1366×768 with a stubbed API covered the Payment links card, the dialog with four links after **Generate**, and the M-Pesa columns. There was no page scroll and no console errors.
- No owner acceptance is claimed.

**Full backend suite: 279/279 passed** (46 more than M21), after the final review fixes, leftover test databases 0. The first full run found that migration 023 failed on new tenants without desktop tables (2 Development migrator tests); it was fixed before handoff (commit 517e6c0).

## Not in this part

- Automatic matching of received payments to customers and acknowledgement receipts are the next part (C+D).
- Monthly balance reminders (E) and the P&L report come after that.
