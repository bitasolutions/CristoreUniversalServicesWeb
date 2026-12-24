# M-Pesa automation — design (24 December 2026)

## Intent

Today staff copy M-Pesa SMS into the system and match each payment to a customer by hand (M14), and send balance
reminders by hand (M19). The owner wants received payments to arrive by themselves, match themselves where it is safe,
and have customers told automatically — receipts, monthly balance reminders, and the account number to pay with —
with every automatic action recorded and visible.

Sequencing decided by the owner: this work comes before the Profit & Loss report (P&L last). Delivery, Invoices Summary,
Paid Invoices and Invoice Balances are skipped.

## Goals

1. Customers carry an **ID number** and a **system account number** (company letter + running number: K1, K2… for Kijani,
   U1… for Universal, M1… for Makeji).
2. Payments arrive by **M-Pesa C2B callback**, **M-Pesa pull**, **Equity Bank** and **Family Bank** notifications, each
   company on **its own callback link**, written into the company's existing `mpesa_details` with `Ho` = the paybill/till.
3. **Auto-matching**, switchable per company: Paybill → system account number, ID number, phone; Buy Goods (till) →
   M-Pesa name and phone, as manual matching does.
4. **Payment receipts** after a match (existing `company_details.SendPaymentReceipt`).
5. **Monthly balance reminders** on a set day to everyone who owes.
6. **Send the system account number** — per customer button and a bulk template.
7. **Automation log** of every automatic action (what, who, when, status), with a screen.

## Non-goals (this round)

- WhatsApp sending — SMS only; WhatsApp is configured and added later.
- STK push, reversal, account balance, KCB/NCBA/Co-op callbacks from the reference project.
- Profit & Loss (next, separately).

## Anti-goals (failure even if it "works")

- A payment posted to the **wrong company** or the **wrong customer**. When in doubt, leave it for manual matching.
- A payment recorded twice (callback + pull + SMS copy of the same M-Pesa code).
- Customers receiving duplicate reminders or receipts.
- A system account number reused, so an old number pays into someone else's account.

## Constraints

- One URL, one database per tenant, server-enforced isolation (project rules). Callbacks are unauthenticated public
  requests: a callback must never reach a database other than the one its link names.
- Additive numbered migrations only (next is `022_…`), SQL Server 2014 (no `STRING_AGG`, `TRY_CONVERT` is fine).
- Port from the read-only reference `CristorePaymentIntegration` (`Mpesa.Api/Confirmation`, `Mpesa.Api/Pull`,
  `Equity/BillerController`, `Controllers/FamilyCallBackController`); do not modify or run it. Keys/secrets are never
  logged or printed.
- Existing tables are reused: `customer`, `mpesa_details`, `tblMpesaApiAuth`, `company_details`, M14
  `mpesa_billing_payment` + `RegularPaymentPoster`, M19 reminder template and `SmsReminderQueue` / `SmsApiSender`.
- Safaricom rejects registered URLs containing words such as "mpesa", "safaricom", "sql", "exe", "cmd", "query".
- Safaricom C2B callbacks may carry a **masked or hashed MSISDN**. Phone matching and "receipt to the paying number" must
  treat a masked number as absent.
- Times shown and scheduled in EAT (`BusinessTime`).

## Approaches considered — routing a callback to the right company

| Approach | Trade-off | Decision |
|---|---|---|
| **Link per company** `…/api/c2b/{tenantCode}-{token}/confirm`, then verify the payload's shortcode against that company's own `tblMpesaApiAuth` | Safaricom/banks register a URL per shortcode/merchant anyway; no shared state to keep in sync; random token stops forged posts | **Chosen by owner** |
| One shared link, shortcode → company map copied into the master registry | Two copies of every number must stay in step; a mismatch posts money to the wrong company | Rejected |
| One shared link, search every tenant database for the shortcode | Slow, grows with tenants | Rejected |

## Decided design

### A. Customer fields and system account numbers (migration 022)

- `customer.IdNo nvarchar(30) NULL` (filtered unique index where not null/blank), `customer.SystemAccountNo nvarchar(20) NULL`
  (filtered unique index).
- Company letter (`company_details.AccountPrefix nvarchar(5)`) set once in Settings; locked once any number is issued.
- Counter row in the existing `dbo.document_counter` (migration 013, `kind varchar(12)`) with kind `SysAccount`; numbers are never reused.
- **Assign numbers** action (Admin): numbers customers without one in `idcustomer` order; rerun fills only blanks.
- New customers get the next number on save. ID number is entered on the customer form; setting **Require ID number**
  makes it mandatory (server-validated).
- Matching normalises case and spaces (`k 12` → `K12`).

### B. Payment intake (migration 023)

- New columns on `tblMpesaApiAuth` (as in the reference): `TillNumber`, `PassKey`, `IsPaybill`, plus
  `CallbackToken nvarchar(64)` (random, regenerable by Admin). `IsPaybill` is the owner's **Paybill / Buy Goods mode**.
- Bank auth tables ported additively: `tblEquityApiAuth`, a Family Bank equivalent, each with `CallbackToken`.
- Inbox table `dbo.payment_callback_inbox` (source, transaction id, shortcode, payload json, status, retries, received
  time, error) — unique on (source, transaction id). The endpoint stores and answers Safaricom/bank immediately; a
  background worker processes the inbox (reference pattern: `MpesaCallbackInboxRepository` + worker + processor).
- Processor writes `mpesa_details` with `FromApi = 1`, `Ho` = the callback's shortcode, `transaction_number` = the
  M-Pesa code, `customer_name` from First/Middle/Last name, `tel` (null when masked). The account the customer typed is
  kept in a new `mpesa_details.BillRefNumber nvarchar(50) NULL`.
- **Duplicate guard:** if `transaction_number` already exists (from SMS, pull or another callback) the row is not
  inserted again; the inbox row is marked `duplicate` and logged.
- Endpoints (anonymous, rate-limited, per company link): C2B `validate` (accepts) and `confirm`; Equity and Family
  notification endpoints in their own payload formats.
- **Pull**: background job per company with pull enabled, every few minutes, using `Shortcode ?? HoCode`, feeding the
  same inbox (reference `MpesaPullWorker`). Settings dialog shows the company's callback links to register.

### C. Auto-matching (settings: **Enable auto matching**, mode from `IsPaybill`)

- Runs on each newly ingested API payment (not on SMS rows; those stay manual).
- Paybill: find customers whose `SystemAccountNo` = BillRef, else `IdNo` = BillRef, else phone = `tel`.
- Buy Goods: name + phone, the same rule as M14 `MpesaCandidates`.
- **Posts only when exactly one customer matches**, through the existing M14 `MatchMpesa` path (same ledger, same
  `mpesa_billing_payment` provenance, actor = `system`). Zero or several matches → left for manual matching, logged with
  the reason ("no match", "3 candidates").

### D. Receipts (existing `SendPaymentReceipt`)

- After a match (auto or manual): SMS with amount, M-Pesa code, new balance. Paybill → matched customer's number;
  Buy Goods → paying number, or the matched customer's number when the paying number is masked.
- Unmatched Buy Goods payment with a real paying number → plain "received KSh X, thank you". One receipt per payment.

### E. Monthly balance reminders (settings: on/off, day 1–28, time default 09:00 EAT)

- Background schedule: on the set day at/after the time, once per company per month (a `last run month` value prevents
  repeats; a missed day catches up later in the same month).
- Recipients: balance > 0, with the M19 SMS-allowed and excluded-number rules; message = the M19 reminder template;
  sending via the existing `SmsReminderQueue`.

### F. Send system account number

- Customer screen button "Send account number"; bulk send from the messaging screen using a new template with
  placeholders `{name}`, `{systemAccount}`, `{paybill}`, `{account}`. SMS only.

### G. Automation log (migration with B or A)

- `dbo.automation_log` (time, kind: intake / match / receipt / reminder / account-number / pull, customer id, phone
  (stored in full; shown on screen the same way the M19 reminder screen shows numbers), M-Pesa code, status:
  done / skipped / failed, message).
- Screen "Automation log" (permission-gated, read-only): date range, kind filter, search, grid, Excel export.

## Build order

1. A — customer fields, numbers, settings, send account number (F) and the automation log (G).
2. B — intake: callback links, inbox, processor, pull, Equity, Family.
3. C + D — auto-matching and receipts.
4. E — monthly reminders.
5. Profit & Loss (separate design).

Each part ends with internal backend tests on isolated databases and an owner UI handoff, per project rules.

## Left to the builder

- Exact payload mapping for Equity and Family from the reference controllers; field names, rate limits, polling interval
  (≈5 min), retry counts, inbox status names.
- Grid columns and filters on the log screen, following UI rules.
- Message wording for receipts and the account-number template default (owner can edit templates).

## Calls I made (for owner review)

- Company letter is locked after the first number is issued; numbers never reused.
- Existing customers are numbered in the order they were added (`idcustomer`).
- ID number is unique within a company.
- SMS-sourced payments are never auto-matched; only API-sourced ones.
- Auto-post only on exactly one match.
- Reminder day limited to 1–28; default send time 09:00 EAT; missed days catch up within the month.
- Masked callback phone numbers are treated as no number.
