# Payment intake (M-Pesa automation Part 2) — design (24 December 2026)

Part 2 of `2026-12-24-mpesa-automation-design.md` (section B). Approved by the owner on 24 December 2026.

## Intent

Payments arrive by themselves in the right company's database instead of being copied from SMS. Each company gets its own
links. Matching and receipts are Part 3; this part only records payments, once, with where they came from.

## Findings that shape it

- No API payment has ever been stored: KijaniWaste has 16,242 `mpesa_details` rows, all from SMS, and `Ho` is empty on all of them.
  universal's `mpesa_details` has no `Ho`, `FromApi` or `ProcessingDate` column.
- `mpesa_details.transaction_number` already has a **unique index** in both live databases. That index is the duplicate
  guard; the processor treats a unique-key violation as "duplicate".
- No Equity or Family table exists in either database; each has one `tblMpesaApiAuth` row.
- Reference (read-only) `CristorePaymentIntegration`: C2B uses inbox + worker; pull queries
  `https://api.safaricom.co.ke/pulltransactions/v1/query` with an OAuth token from `oauth/v1/generate`; Family posts plain
  JSON (C2B field names); Equity logs in (`auth/login/v1`), then calls `validation` and `notification` with a Bearer token.
- Background work already runs inside the API (`SmsReminderDispatcher`); the Worker project is a heartbeat only.

## Approaches

| Approach | Trade-off | Decision |
|---|---|---|
| **A. Safaricom/banks call this app directly** at a public HTTPS address; companies re-register their links | One system, payments within seconds; needs public HTTPS and re-registration | **Chosen** (owner, 24 Dec) |
| B. Keep the reference server receiving and collect from it every few minutes | No re-registration; two systems, delayed payments | Rejected |

Routing (decided in the main design): a link per company, `…/api/pay/{companyCode}/{secret}/…`.

## Decided design

1. **Links.** `https://<app>/api/pay/{code}/{secret}/{c2b/validate | c2b/confirm | family/notify | equity/…}`. No "mpesa"
   in the path. The app resolves the company by code, opens only its database, and compares the secret with the SHA-256
   hash stored there (constant-time). Unknown code or wrong secret → 404, nothing stored, nothing revealed.
   One secret per company, shared by all its sources. Only the hash is stored; an Admin generates or regenerates it and the
   full links are shown once at that moment.
2. **Endpoints.**
   - M-Pesa C2B: `validate` always accepts (`ResultCode 0`); `confirm` stores.
   - Family Bank: `family/notify` stores (C2B field names).
   - Equity Bank: `equity/auth/login/v1` (username + password stored as a password hash) returns a random token valid
     60 minutes (only its hash stored); `equity/validation` and `equity/notification` require it as `Bearer`.
     Validation returns the customer's name when `billNumber` matches a system account number or ID number, and accepts
     unknown numbers too (owner-confirmed call: never block a customer from paying).
3. **Intake.** Every payment is first written to `dbo.payment_inbox` and answered immediately. A unique key on
   (source, transaction id) makes a repeated post harmless.
4. **Processing.** A background service in the API drains each active company's inbox: inserts into `mpesa_details` with
   `FromApi = 1`, `Ho` = shortcode/till/biller code, `BillRefNumber` = what the customer typed, `tel` = paying number or
   NULL when masked/hashed, name = First Middle Last. Unique-key violation on `transaction_number` → `duplicate`. Other
   errors retry up to 5 times, then `failed`. Every outcome is written to the automation log (kind `intake`).
5. **Pull.** Per company switch. Every 5 minutes, for companies with pull on and keys set, query the last 60 minutes and
   put each transaction in the inbox (source `pull`). Pull failures are logged once per run.
6. **Migration 023.** Additive and guarded: the missing `mpesa_details` columns, `mpesa_details.BillRefNumber`;
   `tblMpesaApiAuth.IsPaybill`, `TillNumber`, `PullEnabled`; `company_details.PaymentLinkHash`; `dbo.equity_api_auth`;
   `dbo.payment_inbox`.
7. **Settings.** A "Payment links" card/dialog: Paybill / Buy Goods, till number, pull on/off, Equity username/password,
   "New links" (shows the full links once, with Copy).
8. **M-Pesa screen.** Adds Source (SMS / API) and Account typed columns.

## Non-goals

- Matching, receipts (Part 3), reminders (Part 4); STK push, reversal, balance; registering URLs with Safaricom from the
  app (the owner registers them with Safaricom/banks; the dialog shows what to register).

## Left to the builder

- Inbox status names, retry back-off, rate limits for the public endpoints, exact grid placement of the new columns.

## Calls I made (for owner review)

- One secret per company, shown in full only when generated.
- Equity validation accepts unknown account numbers.
- Masked/hashed phone numbers stored as no number.
- Pull window 60 minutes every 5 minutes; failed processing after 5 attempts stays visible in the log.
