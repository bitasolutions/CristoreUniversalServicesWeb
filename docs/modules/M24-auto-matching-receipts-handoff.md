# M24 Auto-matching and payment receipts — handoff (25 December 2026)

Part 3 of the M-Pesa automation design (parts C and D): `docs/superpowers/specs/2026-12-24-auto-matching-receipts-design.md`.
Plan: `docs/superpowers/plans/2026-12-24-auto-matching-receipts.md`.

## What changed

- **Automatic matching** (Settings › Company settings › Payment links › **Match received payments automatically**, off by default).
  - Only payments that arrive by callback, pull, Equity or Family Bank. Pasted SMS payments stay manual.
  - Only payments received while the setting is on. Turning it on later does not touch older payments.
  - **Paybill:** the account the customer typed is compared with the system account number (`k 12` = K12), then the ID number, then the paying phone with the customers' tel numbers.
  - **Buy Goods:** the saved M-Pesa name or the paying phone, the same rule as the manual suggestions.
  - The payment is posted only when **exactly one** customer matches. It pays the **first unpaid billed month of this year** (desktop "auto clear"). The whole amount goes to that month and is never split.
  - Posting date: the M-Pesa date if it is this year, else today. Username on the payment: `auto`.
  - Anything else stays on M-Pesa › Payments for manual matching. The automation log (kind **Matching**) gives the reason: "No match", "2 candidates", "No unpaid billed month in 2026", "No 2026 billing", "Auto matching is off", or the billing refusal.
  - Each payment is tried once.
- **Payment receipts**, when Company header › "Send payment receipt" is on.
  - After every M-Pesa match, automatic **and manual**, one SMS using the template titled **PAYMENT RECEIPT**.
  - Placeholders: `<Customer Name>`, `<Paid>`, `<Month>` (the month paid for), `<Bal>` (the balance after the payment, as Who owes shows it), `<Name>`, `<Tel>`, `<SysAcc>`, `<Paybill>`, and the new `<Code>` (M-Pesa code).
  - Who gets it: Paybill → the matched customer's tel number. Buy Goods → the paying number, or the customer's number when the paying number is hidden.
  - A customer with SMS not allowed gets none. A missing template or number is logged as skipped.
- **Thank-you for unmatched Buy Goods payments**, sent to the paying number.
  - Uses a template titled **PAYMENT RECEIVED**. Without that template nothing is sent.
  - Matching the payment by hand later sends no second message: every payment gets at most one SMS.
- **Sending** is done in the background through the SMS API (not the mobile-app gateway), within seconds.
  - Every message is logged (kind **Receipts**) as done, skipped or failed.
  - A failed or unclear send is **not retried**, so a customer never gets two messages.
- **Automation log** filter: Payments received, Pull, Matching, Receipts (Payments received and Pull were missing from the filter since M22).
- **Message templates:** the token list includes `<Code>`.

## Before you test

1. **Migration**: tenant **024_auto_matching_receipts.sql**, additive and guarded. It adds:
   - `company_details.AutoMatch`.
   - `payment_inbox.matchstate`, `matchedutc` and `mpesaid`.
   - `dbo.payment_receipt_queue`.

   It applies on the next Development API restart. Deployed databases are not touched.

   **Deploy order for any other environment:** apply 024 to every tenant database **before** this build runs there. Without it, manual M-Pesa matching returns an error and every API payment fails intake and retries until 024 is applied. Production never applies migrations by itself.
2. Messages › Message templates: create the SMS templates, for example:
   - **PAYMENT RECEIPT:** `Dear <Customer Name>, KSh <Paid> received for <Month>, code <Code>. Balance <Bal>.`
   - **PAYMENT RECEIVED (optional):** `Dear <Customer Name>, we received KSh <Paid>, code <Code>. Thank you.`
3. Company settings › Company header: tick **Send payment receipt** if receipts are wanted. The SMS API card must be complete.

## Checklist

1. Payment links › tick **Match received payments automatically** › Save. The card shows "Auto matching On".
2. Pay (or replay a callback) with a customer's system account number as the account. Within seconds:
   - M-Pesa › Payments shows it matched;
   - the customer's month shows paid;
   - Automation log › Matching says "Matched to … by system account number";
   - with receipts on, Receipts says "Receipt: Accepted by the SMS API".
3. Pay with an account nobody has, from a phone two customers share: it stays unmatched and the log says why.
4. Match an older SMS payment by hand: one receipt goes out.
5. Buy Goods mode with a PAYMENT RECEIVED template: a payment from an unknown name and phone gets the thank-you.
6. Untick the setting: new payments are no longer matched.

## Tests

- `AutoMatchTests` 13, including the migration probe and the setting.
- `PaymentReceiptTests` 8.
- Full suite: see PROGRESS.md.
