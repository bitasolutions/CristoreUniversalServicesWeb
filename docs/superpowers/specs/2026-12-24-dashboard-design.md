# Dashboard — short design (24 December 2026)

## Why

The owner wants one screen that shows what is happening in the company at a glance. Home stays the first page; Home is for getting to work, the Dashboard is for seeing how things stand. The owner supplied a mockup; it is the layout reference.

## Decided by the owner

- New **Dashboard** menu item next to Home; Home remains the start page.
- **Admins only**: no new permission is added; ordinary users do not see the menu item, and the API refuses them with 403.
- Colours: the dark navy and blue of the top bar (navy `#0b1f3a` family, blue `#2563eb` accents), as in the mockup.

## What it shows (from the mockup)

Filters: **month** (default: this month, EAT) and **estate** (default: all), plus **Refresh**. "Updated <date, time EAT>" beside the title.

1. **Four tiles**
   - **Active customers**: count of `customer.status = 'Active'`; "+N this month" (customers added this month) and "N inactive".
   - **Collected in <month>**: payments received in the month (`paidtoday` by entry date, the same figures as Collections by date), with a bar showing the percentage of **billed** (below).
   - **Outstanding balance**: total owed today, the same figure as Who owes (current year, owing rows only), and "Owed by N customers".
   - **M-Pesa today**: total and count of `mpesa_details` received today; the unmatched count in amber.
2. **Billed vs collected, <year>**: a bar chart with two bars a month.
   - Billed = the monthly charges of each active customer from their starting month (`balance.charges`).
   - Collected = payments received in that month (`paidtoday`).
   - The current month is month to date; tooltips give exact figures.
3. **Needs attention**: rows with a count, each opening the screen where it is fixed. Rows with a count of 0 are hidden.
   - Unmatched M-Pesa payments today → M-Pesa › Payments (unmatched only).
   - Active customers with charges 0 this year → Billing.
   - Estates with no default charges → Estates.
   - Users who must change their password → Users & roles. The protected `peter` account is never counted or shown, because it is visible only to itself.
   - SMS API key not set → Settings.
4. **Collections by estate, <month>**: one row an estate.
   - Columns: customers, billed, collected, collection rate (a bar; amber below 85%), outstanding.
   - The table ends with a total row. An estate with no customers shows dashes.
   - **Export to Excel**, server-side, like the other reports.

## Approach

- **Read-only.** There is no migration and no new table. The dashboard has one API endpoint, `GET /api/dashboard?month=&estateId=`, which returns everything in one response. Its queries reuse the existing billing balance CTE (Who owes) and the Collections SQL, so the figures match those reports.
- The chart uses the Syncfusion Chart that the project already licenses. If that is too heavy, plain CSS bars are the fallback; that choice is left to the builder.
- Layout follows the UI rules: the screen fits at 1366×768, scrolling happens only inside the screen panel, and there is no page scroll. Below 1200 px the tiles wrap to two a row.

## Other approaches considered

- **Composing the screen from the existing report endpoints in the browser.** This needs no new backend, but it means many calls and repeated work. It also makes "billed per month" awkward, and ordinary report permissions would leak into an admin-only screen. Rejected.
- **A stored summary table refreshed in the background.** This is faster on huge data, but it needs a migration and a job, and figures could be stale. Rejected for now. One request on the existing indexes is enough for these tenant sizes, about 2,000 customers.

## Not in this part

- Drill-down charts.
- A P&L summary, which waits for the P&L report.
- The intake and automation-log tiles (a possible later addition).
