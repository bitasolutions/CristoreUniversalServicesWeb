# M-Pesa automation Part 3: auto-matching and receipts — design (24 December 2026)

Parts C and D of `docs/superpowers/specs/2026-12-24-mpesa-automation-design.md`. Parts A (M21) and B (M22) are built.

## Intent

Payments now arrive by themselves (M22) but staff still match every one by hand on M-Pesa › Payments and choose the month.
The owner wants payments that can only belong to one customer posted automatically, and the customer told by SMS, with
every automatic action in the automation log. When in doubt the payment stays for manual matching.

## Goals

1. **Enable auto matching** setting per company (off by default).
2. API payments (callback, pull, Equity, Family; never SMS-pasted rows) are matched automatically:
   - **Paybill**: the account the customer typed (`BillRefNumber`) against the system account number, then the ID
     number, then the paying phone against the customer's tel numbers.
   - **Buy Goods**: M-Pesa name and phone, the same rule as M14 manual suggestions.
   - Posted only when exactly one customer matches.
3. The month paid for is the **first unpaid billed month of the current year** (desktop "auto clear", owner decision).
4. **Receipts** when `company_details.SendPaymentReceipt` is on, after any M-Pesa match (automatic or manual), using
   the existing **PAYMENT RECEIPT** SMS template.
5. Every match attempt and every receipt is in the automation log.

## Non-goals

- Matching SMS-pasted payments, or payments that arrived before auto matching was switched on.
- Splitting one payment across months (never split, as manual matching).
- Receipts for cash or bank payments entered by hand, WhatsApp receipts.
- Retrying a receipt whose SMS outcome is unknown (it might have been sent).

## Anti-goals

- A payment posted to the wrong customer or month. Any doubt (several customers, no open month, amount missing) → left
  for manual matching with the reason logged.
- A customer getting two receipts for one payment.
- Recording a payment failing because matching or SMS failed. Intake (M22) is never held back by matching.

## Constraints

- Project rules: one database per tenant, additive migration `024_auto_matching_receipts.sql`, SQL Server 2014.
- Reuse the M14 match path (`SqlBillingStore.MatchMpesa` / `ReceivePaymentInTransaction`, `mpesa_billing_payment`,
  billing lock, M-Pesa reference guard), M21 SMS sending (`SmsApiSender`, `SmsReminderRules.Render/Measure`,
  `AutomationLogSql`), the M22 inbox worker scope per tenant.
- `app.AuditEvents.ActorId` must be a real user: automatic matches are recorded in the automation log (ActorId NULL),
  and the regular payment's username is `auto`. Manual matches keep their audit events.
- Masked/hashed Safaricom MSISDNs count as no phone (already null in `mpesa_details.tel` when not a mobile).
- Desktop `tblReceipt` is not used: a desktop still running against the same database would send those rows too.

## Approaches considered

| Where matching runs | Trade-off | Decision |
|---|---|---|
| Inside the intake transaction | Simplest, but a billing problem (no billing generated, lock wait) would make recording the payment fail and retry | Rejected |
| **Separate step in the same inbox worker pass, with a durable "to match" marker on the inbox row** | Payment is always recorded first; a crash between steps leaves the marker, so it is matched on the next pass | **Chosen** |
| A new background service | Another loop, scope and failure log for the same tenants | Rejected |

| How receipts are sent | Trade-off | Decision |
|---|---|---|
| Send inside the match request | A slow SMS API holds a staff member's Match click; no record if the process stops mid-way | Rejected |
| **Queue table + background sender per tenant** | One row per payment (unique), so never two receipts; matches stay fast | **Chosen** |

## Decided design

### Migration 024 (guarded like 022/023)

- `company_details.AutoMatch bit NOT NULL DEFAULT 0`.
- `payment_inbox.matchstate varchar(10) NULL` — `pending` (to try), `done`, `skipped`, `off`; `matchedutc datetime2 NULL`.
- `dbo.payment_receipt_queue`: `id`, `mpesaid int NOT NULL UNIQUE`, `account`, `phone`, `message nvarchar(320)`,
  `kind` (`receipt` / `thanks`), `status` (`pending` / `sent` / `failed` / `skipped`), `createdutc`, `sentutc`, `error`.
  Grants to the runtime role as in 023.

### Matching (C)

- When the inbox processor stores a payment (M22 outcome Stored) it sets `matchstate = 'pending'` if `AutoMatch` is on,
  else `'off'`, in the same transaction. Duplicates/deleted rows get no state.
- After `ProcessPending`, the same tenant scope runs `MatchPending(max)`: each `pending` row, joined to `mpesa_details` by
  transaction number, is handled in its own transaction under the billing lock. The result always sets the state
  (`done` or `skipped`) and writes one `match` log line, so a row is tried once.
- Candidate rules (customers of any status, as manual suggestions):
  - Paybill (`tblMpesaApiAuth.IsPaybill`): BillRef normalised as M21 (upper case, no spaces). Step 1 `SystemAccountNo`,
    step 2 `IdNo`, step 3 phone. A step that finds one customer decides; a step that finds several stops
    ("2 customers have ID number AB123"); a step that finds none moves on.
  - Buy Goods: M14 `MpesaCandidates` rule (saved M-Pesa name equal, or phone equal to contact1/contact2). Exactly one
    distinct customer.
  - Phones compared in the `254…` form (`SettingsRules.KenyanMobile`) on both sides.
- Month: the customer's first `balance` row of the current year; first month from `StartingMonth` whose paid value is
  ≤ 0 (the `OpenMonths` rule). None → skipped "No unpaid billed month in 2026". No balance row → skipped "No 2026 billing".
- Posting date: the M-Pesa transaction date when it is in the current year and not in the future, else today (EAT).
- Posting reuses the M14 match path (same checks, `mpesa_billing_payment`, status 1), with username `auto` and no audit event.
  A validation refusal (e.g. M-Pesa code already used by a desktop payment) → skipped with that message.
- Log messages (kind `match`): done "Matched to K12 JOHN DOE for March 2026 by system account number"; skipped
  "No match", "3 candidates", "No unpaid billed month in 2026", or the refusal text.

### Receipts (D)

- Enqueued in the same transaction as the match (automatic and manual) when `SendPaymentReceipt` is on; one row per
  M-Pesa payment (unique `mpesaid`, insert ignored if present).
- Recipient: Paybill → the matched customer's contact1. Buy Goods → the paying phone if it is a real mobile, else the
  customer's contact1. A customer with SMS not allowed gets no receipt (row `skipped`, logged).
- Message: the **PAYMENT RECEIPT** template rendered with `<Customer Name>`, `<Paid>`, `<Month>` (month paid for),
  `<Bal>` (the customer's balance after the payment, the Who owes figure), `<Name>`, `<Tel>`, plus a new web token
  `<Code>` (M-Pesa code). Missing template → `skipped` "Create an SMS template titled PAYMENT RECEIPT."
- **Thank-you for unmatched Buy Goods** (owner improvement): when a Buy Goods API payment is left unmatched (or auto
  matching is off) and the paying phone is a real mobile, enqueue kind `thanks` using template **PAYMENT RECEIVED**
  (`<Customer Name>` = M-Pesa first name, `<Paid>`, `<Code>`). Missing template → nothing queued and no log line. A later
  manual match of that payment sends no second message (unique `mpesaid`).
- Sender: a background dispatcher (like M19 `SmsReminderDispatcher`) per tenant claims `pending` rows (UPDLOCK, READPAST)
  and sends through `SmsApiSender` (API gateway only; mobile-app gateway → `skipped`). Accepted → `sent`; refused or
  unknown → `failed`, not retried. Each outcome is one `receipt` log line.

### Screens

- Settings › Payment links dialog: checkbox **Match received payments automatically** (settings.write), shown on the card.
- Automation log: new kinds **match** and **receipt** in the filter.
- Message templates: no change (the owner creates PAYMENT RECEIPT / PAYMENT RECEIVED as any template); the template
  dialog's token help lists `<Code>`.
- M-Pesa › Payments: automatically matched rows show as matched (status 1), as now.

## Left to the builder

- Batch sizes, exact SQL, inbox/queue status column sizes, dispatcher poll (15 s like the other queues).
- How `<Bal>` is computed, as long as it equals Who owes for that account.

## Calls I made (for owner review)

- First unpaid month of the current year; a payment from last year's date posts with today's date (current year only, as manual).
- Desktop account numbers are not matched (the owner listed system account number, ID number and phone).
- Receipts respect the customer's "SMS allowed" flag.
- Receipts also for manual M-Pesa matches (desktop behaviour), not for cash/bank payments.
- Payments that arrived before auto matching was on are not matched automatically.
- Unknown SMS outcome is not retried, to avoid a double receipt.
