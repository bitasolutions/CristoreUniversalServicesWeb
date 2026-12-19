# M13 Regular-customer billing — design

Date: 19 December 2026. Status: approved by the owner ("continue", 19 December 2026). Plan: docs/superpowers/plans/2026-12-19-m13-regular-billing.md.

## Why

Yearly billing of regular (Cash category) customers is the most important part of the app. Clients run it once a year (about 2 January) from the desktop GeneralList, then record payments all year; the balance each customer sees depends on it. The web port must be easy to run, safe to run more than once, auditable, and work directly on existing client databases so clients can be moved over without conversion. Every payment must also be recorded as income in the money accounts (M12).

## What the data shows

Checked read-only in KijaniWaste (live 2026 data) and universal.

- The working record is `dbo.balance`: one row per customer per year with `charges`, `bf` (brought forward), `OpeningBalance`, `CBalance` and 12 month columns.
- A month column is the **total received in that month** (not an allocation). Each payment is one `paidtoday` row (`PaidMonth` = month received, e.g. `august/2026`) plus one `customer_statement` line (`statementcomment='Payment'`, `paid`=amount, memo = transaction number). In 2026, 5,006 of 5,010 payments were M-Pesa.
- Balance shown = months elapsed × charges + bf − total received (desktop `Balances()`; a closed year uses 12 months).
- Generation (desktop "All Estate Create") inserts the new year's rows, sets bf = OpeningBalance = CBalance from the previous year, and writes 12 `Invoice/Bill` statement lines (`Jan/2027` … `Dec/2027`, amount = charges).
- Defects found: 2025 bills generated three times (44,208 lines instead of 15,000), because only `balance` rows were checked; 206 customers added during 2026 have no bill lines; "Change Charges" rewrites every year; 52 credits and 8 unpaid zero-bf customers were reset to 0; payments for a closed year entered after rollover never reach the next year's bf. The desktop's "Selected Estate Create" and "B/F Update" buttons create incomplete rows.
- Only monthly customers matter (quarterly/half-yearly/yearly tables unused since 2023).

## Goals

1. **Generate a year** for all active regular customers, from a preview, in one confirmed step.
2. **Record a payment** for a regular customer (Cash, M-Pesa, Bank transfer) exactly as the desktop stores it, and as income in the money accounts.
3. **Audit everything**: every run and every payment records who, when and exactly which rows it changed; mistakes are reversed, never edited away.
4. Work on existing client databases with additive changes only; the desktop keeps reading the same data during the switch-over.

## Non-goals

- M-Pesa matching (next module; it will post through the same payment writer, which answers "what was updated").
- Quarterly/half-yearly/yearly billing, printing/Excel of GeneralList, "Remove all data".
- Cleaning up historical defects (tripled 2025 bills etc.); offered separately later.
- Credit-customer invoices (M12, unchanged).

## Anti-goals

- Never double-bill: a second run, a crash half-way, or the desktop running too must not duplicate rows or bill lines.
- Never silently change a closed year or another year's charges.
- No figure on screen without a stored source a user can open.

## Approaches considered

- **A. Existing tables, safe generator (chosen by the owner).** Same `balance`/`paidtoday`/`customer_statement` writes as the desktop, plus a run log, preview, per-customer idempotency and money movements. No client data conversion; desktop compatible.
- B. New ledger model. Cleaner, but every client database needs conversion and the desktop can no longer read it. Rejected.
- C. Month-by-month billing. Changes how balances and statements read for clients. Rejected for now.

## Design

### Billing run (generate a year)

Screen **Billing** (top menu Customers → Billing; card on Home). Year picker (default next year in December, else current year).

1. **Preview** (read-only, server-computed): one line per active regular customer with no row for that year — account, name, estate/house, charges, previous-year bf, previous-year received, **new bf** and flags:
   - *Credit carried* (new bf < 0) — kept as credit, not zeroed.
   - *Paid nothing all year*.
   - *New customer* (no previous-year row): bf = 0; bills from the starting month (customer creation month when created in that year, else January).
   - *Already has row, missing bills* — only the missing bill lines are added.
   Totals: customers, total bills, total bf. Filters: estate, flag. Paged (15).
2. **Confirm** (permission `billing.generate`, Admin always): re-computes on the server inside one transaction (never trusts the preview), takes an application lock per tenant+year, and for each customer inserts the `balance` row and the missing `Invoice/Bill` lines only (unique check on account + `Mmm/yyyy`). Values match the desktop columns (`code=''`, months 0, `StartingMonth`, `EstateId`, `charges`, bf = OpeningBalance = CBalance).
3. A **run record** is written with the user, time, year, counts, totals and one line per customer (row id created, bill lines created, bf and its inputs). Re-running later just fills gaps and logs another run. A run screen lists runs; opening one shows its lines.

New bf formula (closed previous year): `12 × previous charges + previous bf − previous received`. Negative values are kept (credit). Previous-year charges are the charges stored on that year's row.

### Recording a payment

From Billing (customer search → "Receive payment") and later from M-Pesa matching. Fields: customer, date (no future), amount, mode (Cash / M-Pesa / Bank transfer; bank account required for Bank transfer; M-Pesa needs a transaction number, unique), notes. Permission `billing.payments`.

One transaction, through one writer (`RegularPaymentPoster`):
- `paidtoday` row (`PaidMonth` = `monthname/yyyy` of the payment date, `PaidMode` Cash/Mpesa/Bank, `TransactionNo`).
- `customer_statement` `Payment` line (paid = amount, memo = transaction number or receipt number).
- `balance` month column of the payment year **+= amount** (add, not overwrite).
- `money_movement` +amount to Petty cash / Mobile money / chosen bank (new source kind `CustomerPayment`) — this is the **income** record.
- If the payment year is already closed by a later generated year, that later row's bf/OpeningBalance/CBalance are reduced by the amount (and every following year), logged.
- A **payment record** (new table) stores a receipt number and every row id it touched with before/after values.

Reversal (with reason; same permission plus `billing.reverse`) writes the opposite entries (negative statement line, month column −amount, negative money movement, bf adjustments) and marks the record reversed. Nothing is edited or deleted.

### Income

All regular-customer payments become money movements from go-live. Credit-invoice receipts (M12) already are. An **Income** view on Money lists money in by date/account/source. Historical desktop payments are not back-posted (they predate the accounts' opening balances).

### Charges

Changing charges (M05) stays per year. Generation copies the customer's current charges into the new year's row.

### Schema (migration 014, additive)

- `billing_run`, `billing_run_line`, `regular_payment`, `regular_payment_effect` (row touched, column, before, after).
- Widen `CK_money_movement_sourcekind` with `CustomerPayment`.
- Unique filtered index to stop duplicate bill lines going forward is **not** added (existing data has duplicates); the writer checks instead, under the run lock.
- Permissions `billing.read`, `billing.generate`, `billing.payments`, `billing.reverse` (widened permission CHECK). Grants: runtime role gets INSERT on the new tables, no UPDATE/DELETE on run/payment/effect tables.

## Left to the builder

Screen layout within UI rules (modals, no page scroll, pager), SQL shape, exact naming of DTOs and endpoints, test design.

## Calls I made (owner to check)

1. Credits are carried as negative bf (desktop zeroed 52 in KijaniWaste).
2. A customer who paid nothing with zero bf is billed the full year (desktop zeroed them); flagged in the preview.
3. New customers are billed from their starting month.
4. Income starts at go-live; history is not back-posted.
5. Payment month = month the money was received (as the desktop does).
