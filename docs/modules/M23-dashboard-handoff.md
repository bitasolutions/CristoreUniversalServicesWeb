# M23 Dashboard — handoff (24 December 2026)

Design: `docs/superpowers/specs/2026-12-24-dashboard-design.md`. Plan: `docs/superpowers/plans/2026-12-24-dashboard.md`. New in the web port (the desktop had none).

## What changed

- **Dashboard** in the top menu, next to Home. Home is still the first page.
- **Admins only.** Other users don't see the menu item, `/dashboard` sends them back to Home, and the API refuses them with 403 even if they hold every permission. No permission was added.
- **Filters:** month (this month and the 23 before it) and estate (all, or one). **Refresh** reloads. "Updated" shows the time of the figures in EAT.
- **Tiles**, in the top bar's navy:
  - **Active customers**: "+N" are customers whose account date falls in the month; "N inactive" counts every status other than Active.
  - **Collected in <month>**: payments entered in the month, the same figure as Collections by date. The bar shows the share of **billed**.
  - **Billed** is each active customer's monthly charge once their starting month has come.
  - **Outstanding balance** is the Who owes figure:
    - for a past year, all 12 months count;
    - for this year, what is owed today, whichever month is selected (only Billed and Collected follow the month);
    - for a future year, only a balance already carried forward into that year.

    "Owed by N customers" counts the customers who owe.
  - **M-Pesa today**: today's M-Pesa payments and how many are unmatched (shown in amber). This tile is never filtered by estate.
- **Billed vs collected** for the year: one pair of bars a month. Hover a month for the exact figures. Months still to come are empty.
- **Needs attention**: only rows with something to fix are shown, and each opens the screen where it is fixed.
  - Unmatched M-Pesa payments today → M-Pesa payments.
  - Active customers with charges 0 this year → Billing.
  - Estates with no default charges (up to 3 names) → Estates.
  - Users who must change their password → Users. The protected `peter` account is never counted.
  - SMS API key is not set → Settings.
- **Collections by estate** for the month:
  - Columns: customers, billed, collected, collection rate and outstanding.
  - A rate below 85% shows in amber.
  - An estate with nothing to show has dashes and a light amber row.
  - Customers without an estate get a "(No estate)" row, so the table adds up.
  - A total row closes the table.
  - **Export to Excel** downloads the same table.

## How to try it

1. Sign in as an Admin → **Dashboard**.
2. Compare the tiles with Customers › Billing:
   - **Outstanding** with **Who owes**: same year, all estates, owing only.
   - **Collected** with **Collections by date**: the first to the last day of the month.
3. Choose an estate: every figure except M-Pesa today follows it.
4. Click a **Needs attention** row; it opens the matching screen.
5. **Export to Excel** and check the rows and the total.
6. Sign in as an ordinary user: there is no Dashboard in the menu.

## Notes

- The dashboard is read-only. It needs no migration and changes no data.
- A customer moved to another estate this year: their charges and debt stay with the estate on their billing row (as in Who owes), while their payments and count follow the estate on the customer (as in Collections by date). Both estates' rates can look off until next year's billing row is generated.
- No chart package was added; the chart is drawn with plain bars.

## Verification

**Full backend suite: 284/284 passed** (5 new), leftover test databases 0.

- The 5 new backend tests cover:
  - figures matching the reports, with the estate filter and a past year;
  - a future month showing zeros;
  - the needs-attention rows, with protected administrators excluded;
  - admins only for the screen and the export, and the Excel contents;
  - bad filters refused.
- Strict TypeScript and the Angular development build passed.
- Headless Edge check with a stubbed API:
  - 1366×768 and 1920×1080 fit without any scroll; at 1024 only the screen panel scrolls;
  - no console errors;
  - a user sees no menu item and is sent to Home.
- No owner acceptance is claimed.
