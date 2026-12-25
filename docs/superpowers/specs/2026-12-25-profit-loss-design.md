# Profit & Loss report — design (25 December 2026)

## Intent

The owner asked to "move to P&L report" as the last part of the reports work. Delivery, Invoices Summary, Paid Invoices and Invoice Balances are skipped. The desktop P&L (`sp_PnL` + `profit.frx`) cannot be copied:
- its income counts only credit-invoice payments, not the monthly customer payments that are most of the money;
- its profit is always 0 (`SELECT @expense amount` never assigns);
- it truncates a shared `pnl` table.

## Decisions (owner)

- **Income = money received** in the chosen dates (approved 25 December 2026), the same figures as Accounts › Income.
- **Payment corrections count.** When a received payment's amount is corrected on the month-by-month screen (`CustomerPaymentEdit` money movements), the difference counts as income, in the P&L **and** on the Income screen, so both agree with the money account balances. Today the Income screen ignores corrections.
- Expenses = every expense dated in the range, by expense type, including "pay later" bills (as the desktop did; stated to the owner, not objected to).

## Approaches

1. **Read-only report from the existing tables (chosen).** No new tables, no migration, the same SQL rules as the Income and Expenses screens.
2. Reuse `sp_PnL` and the `pnl` table: wrong income, broken profit, shared table. Rejected.
3. A 12-month column P&L: more than asked. It can come later on the same query.

## What it does

- **Screen:** Accounts › **Profit & Loss** (`/accounts/profit-loss`), plus a Home card in the Reports group.
- **Dates:** From and To, defaulting to the first of this month and today (EAT).
- **Income (money received):**
  - Regular payments (billing): `CustomerPayment` (reversals are negative) plus `CustomerPaymentEdit`;
  - Invoice payments: `InvoicePayment` plus `Reversal`;
  - Total income.
- **Expenses (by expense date):** one line per expense type (`expenses_category`; "No type" when missing), sorted by name, then Total expenses.
- **Profit** = total income − total expenses. A negative profit shows in red, labelled "Loss".
- **Print** (PDF preview, as Who owes) and **Excel**, both with the company header and the dates.
- **Access:** holders of both `accounts.read` and `expenses.read`; Admin always. The API returns 403 otherwise.
- **Validation:**
  - From after To gives 400 "Choose a from date on or before the to date.";
  - a range over 366 days gives 400 "Choose at most one year.".

## Income screen change

- `Income` adds `CustomerPaymentEdit` to the movements it lists and totals.
- Source label "Payment correction". The `regular` source filter includes it.

## Non-goals and anti-goals

- No accrual or "billed" income view, and no cash-basis expenses.
- **Anti-goal:** a P&L income total that differs from the Income screen total for the same dates.

## Left to the builder

Layout within the UI rules (no page scroll), PDF and Excel styling (reuse the report helpers).
