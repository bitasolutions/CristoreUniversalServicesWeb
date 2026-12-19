# M13 Regular-customer billing and payments

Owner decisions (19 Dec 2026):
- **Approach A:** keep the desktop tables (`balance`, `paidtoday`, `customer_statement`) and write them exactly as the desktop does, so the desktop keeps reading the same data during switch-over. Add a run log, a payment record that keeps every value it changed, and reversal instead of edits.
- **Every regular payment is income:** it is recorded in the money accounts (Cash → Petty cash, M-Pesa → Mobile money, Bank transfer → chosen bank).
- **Test databases are always deleted after the tests** (only the exact `CristoreServicesManagement_Internal_<12 hex>_Master|A|B` names).

Calls the owner accepted with the design:
1. Credits (overpayments) are carried into the new year as negative B/F. The desktop reset them to 0.
2. A customer with zero B/F who paid nothing is billed the full year (desktop reset them to 0). These are flagged "Paid nothing".
3. New customers are billed from their starting month: the month their account was opened, when that is in the billed year.
4. Income starts at go-live. Past desktop payments are not added to the money accounts.
5. A payment counts in the month it was received, as in the desktop.

Spec: docs/superpowers/specs/2026-12-19-m13-regular-billing-design.md. Plan: docs/superpowers/plans/2026-12-19-m13-regular-billing.md.

## Decisions made during the build (check these)
- **Whole shillings only.** The desktop month columns hold no cents, so a payment like 500.50 is refused.
- **No payment before its year is generated.** It is refused with "Generate {year} billing first."
- **One receipt number series.** Regular payments use the same RCT- numbers as invoice payments.
- **The built-in User role gets all four billing permissions,** including generate and reverse (the M07 rule). Untick them on the role if only Admin should generate or reverse.
- **New customers' first year looks different on the desktop.** The web bills them from the starting month; the desktop balance screen ignores the starting month and shows a whole year owed.
- **Reversals show on the desktop.** A reversal appears as a negative payment line dated the reversal day, under the original month, so the statement nets to zero.
- **One lock for all billing writes.** Generation, payments and reversals take one lock per tenant database. A payment cannot slip in between closing a year and writing its B/F. The desktop cannot take this lock: avoid running desktop "All Estate Create" at the same moment. Its own check (any row for the year) stops it once the web has generated the year.
- **Duplicate M-Pesa codes are refused.** A code already in `paidtoday` (desktop or web) is refused, unless the web payment that used it was reversed. Bank references are not checked.

## Migration 014_regular_billing.sql (additive)
- **New permissions:** billing.read, billing.generate, billing.payments, billing.reverse. The built-in User role gets all four.
- **Money movements:** `money_movement` source kinds gain `CustomerPayment`.
- **New tables:**
  - `billing_run` and `billing_run_line`: one line per customer, with the row id, the bills added and the figures the B/F came from.
  - `regular_payment` and `regular_payment_reversal`: the reason, who reversed it and when.
  - `regular_payment_effect`: every row added and every value changed, with its before and after value.
- **Grants:** the new tables are insert-only. `paidtoday` and `customer_statement` gain SELECT and INSERT. No DELETE anywhere.
- **Where it ran:** applied by the Development API to tenant-a (universal) and tenant-b on 19 Dec 2026. KijaniWaste is not a registered tenant and was not changed.

## Migration 015_billing_indexes.sql (additive)
- Adds three indexes: `IX_balance_account_year`, `IX_customer_statement_account_billyear` and `IX_paidtoday_transactionno`. Each is created only if its table exists and the index is missing.
- **Why:** the live tenants have only primary keys on these tables. Without the indexes, each customer lookup in **Generate** and each M-Pesa duplicate check scans the whole table while holding locks.
- No table, column or row changes. The desktop app's queries only get faster.

## API
- **Billing year:**
  - `GET /api/billing/preview?year&estateId&flag&skip&take` (billing.read): computed by the server; nothing is written.
  - `POST /api/billing/runs {year}` (billing.generate): allowed for last year, this year or next year. It recomputes under the lock, adds only missing rows and bills, and records the run. When there is nothing to add it returns 400 "Nothing to generate".
  - `GET /api/billing/runs` and `GET /api/billing/runs/{id}?search` (billing.read).
  - `GET /api/billing/estate-options` (billing.read).
- **Payments:**
  - `GET /api/billing/customers?search` (billing.read): customers with a balance row and their current balance.
  - `GET /api/billing/payments` and `GET /api/billing/payments/{id}` (billing.read). The detail includes `effects`.
  - `POST /api/billing/payments` (billing.payments).
  - `POST /api/billing/payments/{id}/reverse {reason}` (needs billing.reverse **and** billing.payments, because a reversal posts money too). The screen shows **Reverse payment** only to users who have both.
  - Users with billing.payments can also list bank accounts (`GET /api/money-accounts`), so they can choose one for a Bank payment.
- **Income:** `GET /api/money/income?from&to&accountId&source=regular|invoice` (accounts.read).

## What a payment writes (one transaction)
1. A `regular_payment` row with an RCT number.
2. A `paidtoday` row: paidmode `CASH`, `Mpesa` or `Bank`; paidmonth `august/2026`; payment_id = RCT number; transactionno = the M-Pesa code or reference (or the RCT number for cash).
3. A `customer_statement` Payment line: paid = amount, memo = the code.
4. The month column of that year's `balance` row goes up by the amount.
5. If later years are already generated, their bf, openingbalance and cbalance each go down by the amount.
   A reversal puts the amount back on every later year that exists at that time, including years generated after the payment (their B/F already counted it).
6. A `money_movement` CustomerPayment entry: this is the income.
7. One `regular_payment_effect` row for each item above.

## Screens
- **Customers › Billing** (also a Home card) has three tabs:
  - **Generate:** pick the year, estate and flag; see the totals and flag counts, then the preview table; **Generate** asks for confirmation, then opens the run.
  - **Runs:** the run log; each run opens its customer lines.
  - **Payments:** filters and **Receive payment**. Each payment opens to show **What was updated** (before → after) and **Reverse payment**.
- **Accounts › Income:** date range, account and source filters, total and per-account totals.

## Who gets billed
- A customer whose account date is after the billing year is not billed for that year.

## Read-only check on KijaniWaste (live 2026 data)
- **A 2027 preview** would list 1,302 customers: 16 with credit carried, 53 who paid nothing, 3 with no 2026 row. Total B/F would be about 5.09 million.
- **A 2026 preview** would offer the missing bills for 205 customers added during 2026.
- **Speed:** the preview queries take about 0.3 s.

## Verification
- Backend: 135 of 135 tests passed. 0 test databases remained. This includes the four tests added for the review fixes.
- Frontend: the development build passed.
- Development API restarted and migration 014 applied to both tenants. Nothing was checked in a browser.

## Owner checklist (test in tenant-b first; tenant-a holds real data)
1. **Preview:** Billing › Generate, year 2027. Read the flags, and filter by estate and by flag.
2. **Generate:** generate 2027 and open the run. Generate again: it should say "Nothing to generate for 2027".
3. **Receive:** Billing › Payments › Receive payment once by Cash, once by M-Pesa and once by Bank transfer. Open each payment and read "What was updated". Then check Accounts › Money accounts.
4. **Closed year:** pay into 2026 after 2027 exists; the customer's 2027 B/F should drop by that amount. Reverse that payment and see it restored.
5. **Refusals:** a payment of 500.50, a future date, a repeated M-Pesa code, and a date in a year that is not generated should all be refused.
6. **Income:** Accounts › Income should show regular and invoice payments.
7. **Desktop:** open the same customer in the desktop app and check that its balance and statement match.
