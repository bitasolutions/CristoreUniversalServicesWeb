# M20 Collections by date — handoff (24 December 2026)

Owner instruction: "continue with next, i have tested" after M19.2. Collections by date was the next agreed module.

## Source

- Desktop: `Frm/Invoices/PaidByDate` (screen) and `Report/ReportPaidByDate` ("Payment Entry By Date"), query `InvoicingService.GetpaidBydate`.
- `UniversalServices` and `UniversalServices-lic` are byte-identical for all four files, so there were no differences to choose between.
- Desktop behaviour: From/To (default today) on `paidtoday.entrydate`, name search, a list, and a report grouped by entry date with a sub-total per day and a grand total. Columns: entry date, update date, customer, month, mode, transaction no, amount, M-Pesa paid date.

## What was built

- `GET /api/billing/collections?from&to&estateId&mode&search&skip&take&all`, which needs `billing.read`. It is read only and adds no migration.
  - `paidtoday` already has `SELECT` for `app_runtime` through migration 014.
- Screen: **Customers › Billing › Collections by date**, plus a Home card.
  - Filters: From/To (default today), estate, mode, and search on name, account or reference.
  - Summary bar: total collected, number of payments, number of days, and totals by mode.
  - A **By day** list on the left with each day's total. Clicking a day shows that day only.
  - A grid of 15 rows with **More**, newest first.
- **Print:** the desktop layout, grouped by entry date, with a sub-total per day and a grand total.
- **Excel:** two sheets, *Collections* (every row) and *By day*.
- Print and Excel take every matching payment, up to 20,000. Above that they refuse and produce no partial file. The whole KijaniWaste history is 18,268 rows.

## Differences from the desktop (my calls)

| Change | Why |
|---|---|
| Payments of accounts no longer in `dbo.customer` are listed as "Unknown customer (account not found)" | The desktop's inner join hides them. In KijaniWaste that is 250 payments and KES 106,650 across 75 accounts (2024-03-30 to 2026-03-02). A collections total should match the money recorded. |
| Reversals (negative `paidtoday` rows written by the web Reverse) are included and shown in red | The day and grand totals are then net collections. |
| Mode is shown upper-cased, and a blank mode is shown as "Not recorded" | Live data mixes `MPESA`, `Mpesa`, `CASH` and blank, and those should total together. |
| Estate and mode filters, and totals by mode | These match the other billing reports. An estate filter leaves out unknown accounts, which have no estate. |
| Ordered newest first by entry date, then entry id | The desktop ordered by customer id, which is not meaningful for a dated list. |
| The M-Pesa date is the first `mpesa_details` row for the reference | A repeated transaction number can then never count a payment twice. Live data has no repeats. |

**Not the same as Billing › Payments (M13).** That screen lists only payments entered in the web app, from `regular_payment`. This report reads `paidtoday`, which holds every collection from the desktop and the web.

## Verification

- `CollectionsTests` 4/4 passed. They cover:
  - Range edges, ordering, paging, totals by day and by mode, and the M-Pesa date.
  - Deleted accounts, reversals and blank modes.
  - The mode, search, estate and LIKE-escape filters.
  - Permission and validation errors.
  - Tenant isolation.
  - Refusing more than 20,000 rows for print and Excel while the screen still pages.
- Strict TypeScript check and the Angular development build passed.
- Headless Edge check with a stubbed API:
  - The screen, the By day click, the print preview and the Excel download, whose two sheets were inspected.
  - No page scroll and no console errors.
- A read-only timing on KijaniWaste: the whole history took 93 ms.
- Full backend suite: see PROGRESS.md.

## Owner checklist

1. Open Customers › Billing › Collections by date. It shows today's entries.
2. Pick a range such as 2026-08-01 to 2026-08-31. Check the total against the desktop "Payment Entry By Date" for the same range. It can be higher by the payments of deleted accounts and lower by any web reversals.
3. Click a day in By day. The list shows that day only.
4. Try the Estate, Mode and Search filters.
5. Print. Check the sub-total under each day and the grand total.
6. Excel. Check the *Collections* and *By day* sheets.

## Follow-up (24 December 2026, owner feedback)

- By day list uses radio buttons. Choosing a day shows only that day but keeps From/To unchanged; **All days** (top row) goes back to the whole range. Refresh keeps the chosen day and also refreshes the list. Changing a filter returns to All days.
- Account column hidden in the grid (search still matches accounts; Print/Excel still include it). By day panel widened, with a count column.
- **Print day totals**: one line per day with mode totals and grand total — for the chosen day, or for every day in the range when All days is selected.
- Home page regrouped: greeting/date, Find a module, quick actions, and grouped cards (Customers & billing, Reports, Payments & messaging, Accounts & suppliers, Administration) with "x of y available"; modules without access show "No access".
- Checks: strict TypeScript and development build passed; headless Edge with a stubbed API only (radio day/All days requests, hidden Account, day totals PDF, Home layout/search, no document scroll, no console errors).
