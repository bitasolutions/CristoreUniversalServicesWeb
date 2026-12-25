# M27 Profit & Loss — handoff (25 December 2026)

Design: `docs/superpowers/specs/2026-12-25-profit-loss-design.md`. Plan: `docs/superpowers/plans/2026-12-25-profit-loss.md`.

## What changed

New **Accounts › Profit & Loss** screen (`/accounts/profit-loss`) and a **Profit & Loss** card in the Home Reports group. It is read-only.

- **Dates:** From and To; default the first of this month to today (EAT). At most one year.
- **Income (money received):**
  - **Regular payments:** billing payments, net of reversals and payment corrections;
  - **Invoice payments:** net of receipt reversals;
  - **Total income.** It is the same total as **Accounts › Income** for the same dates.
- **Expenses (by type):** every expense whose expense date is in the range, paid when entered or saved as a pay-later bill, one line per expense type. Old expenses with no type show as **No type**. Then **Total expenses**.
- **Profit** = total income − total expenses. When it is negative the line says **Loss** in red.
- **Print:** PDF preview with the company header. **Excel:** one sheet with the same lines.
- **Who sees it:** users holding both **accounts.read** and **expenses.read**; Admin always. Others get no menu item or card, and 403 from the API.

The desktop P&L (`sp_PnL`) is not used. It counted only invoice payments as income and always showed a profit of 0.

### Income screen

When a payment's amount is corrected on the month-by-month screen, the difference (plus or minus) now counts as income. Before this change the Income screen ignored corrections, so its total could differ from the money account balances. Corrections show with Source **Payment correction** and are included in the **Regular payments** filter.

### Print header

The company header endpoint used on printed reports now also opens to users holding both P&L permissions, so they can print the P&L without billing access. It returns only the company name, address, contacts and logo.

## Migration

None.

## Manual checks for the owner

1. As Admin, open **Accounts › Profit & Loss**. This month to today loads.
2. Pick last month. Compare **Total income** with **Accounts › Income** for the same dates: they are equal.
3. Compare **Total expenses** with **Accounts › Expenses** for the same dates.
4. Pick dates with more expenses than income: the last line says **Loss** in red.
5. Pick a From date after the To date. The date pickers prevent it; the API returns "Choose a from date on or before the to date."
6. Press **Print**: the preview shows the header, dates, lines and the Profit/Loss row. Press **Excel**: the file opens with the same figures.
7. Correct a payment amount on the month-by-month screen. Income shows a **Payment correction** line for the difference, and the P&L total income changes by the same amount.
8. Sign in as a user with only accounts.read (no expenses.read): there is no Profit & Loss menu item or Home card.
9. The page never scrolls; the statement scrolls inside its panel on a small window.

## Verification

- Backend: 5 new tests in `ProfitLossTests`. Full suite 347/347 passed.
- Strict TypeScript and Angular development build passed.
- Headless Edge check with a stubbed API only: the screen renders a loss in red, the Print dialog opens, Excel downloads, no page scroll, no console errors.
- No owner acceptance claimed.
