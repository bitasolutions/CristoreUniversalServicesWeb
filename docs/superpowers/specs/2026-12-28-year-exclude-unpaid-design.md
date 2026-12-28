# Generate a year: exclude customers who stopped paying, and reactivate them

Date: 28 December 2026 (EAT). Owner request: "When generating annual list, add a checkbox to exclude customers who have not paid
anything last 1 year. Add option to re-add an excluded customer, to reactivate a disabled customer."

## Intent

Customers who left (or stopped paying) keep being rolled into every new year, piling up bills and reminder noise. The owner wants
the yearly generate to drop them, and a one-click way to bring one back when they return.

## Owner decisions (28 December 2026)

- Excluded customers are **skipped and marked InActive**: no row and no bills for the new year, and their status becomes `InActive`,
  so they also leave reminders and other active lists.
- **Re-adding and reactivating are one action.** "Reactivate" sets the customer back to `Active` and adds their row and bills for the
  generated year(s) they missed.
- "Paid nothing in the last year" means **no payment in the 12 months before the run, and they owe** (new brought-forward above zero).
  A customer who paid ahead and still has credit is never excluded.

## Approaches considered

1. **Skip and mark InActive, reactivate adds the missed year (chosen by the owner).** One state to look at (status); reminders and
   lists already ignore InActive customers.
2. Only skip this year, keep Active, add one by one from the Generate screen. Rejected by the owner: the customer would still get
   reminders and appear in active lists.

## Design

### Who is excluded

Only customers the run would create a new row for (active regular customers with a previous-year row and no row in the year).
Rows that already exist with missing bills are never excluded. A customer qualifies when:

- the new brought-forward is above zero, and
- the net of their `customer_statement` lines with `statementcomment='Payment'` dated in the 12 months up to the business date
  (EAT) is zero or less (a payment and its reversal cancel out).

They get a new preview flag **"No payment 12 months"**, always shown and filterable, so the list can be checked before ticking the box.

### Generate a year screen

- Checkbox: **"Exclude customers with no payment in 12 months who owe (they become InActive)"**, off by default.
- When ticked, the preview totals (customers, bills, brought-forward) leave those customers out, and the summary shows
  "To be made inactive: N". Their lines stay in the list, marked, with no bills.
- The confirm text says how many become InActive. The server recomputes the list under the billing lock (the preview is never trusted).

### Server

- `BillingRunInput(int Year, bool ExcludeUnpaid = false)`; preview takes `excludeUnpaid`.
- Generate with the box ticked: for each qualifying customer, `UPDATE customer SET status='InActive'` (only if still Active), and
  record a line in a new table `billing_run_inactive` (run, account, customer id, new bf it would have had, when reactivated and by
  whom). Audit `BillingGenerated` gains the count.
- New migration `030_billing_run_inactive.sql` (additive): the table, its index, grants to `app_runtime`.
- `POST /api/customers/{id}/reactivate` (permission `customers.write`): customer must be InActive (409 otherwise). Sets `Active`;
  then, for each year that has a billing run and is not before the current business year, if this is a regular customer with no row
  in that year, adds the row and bills exactly as Generate would (brought-forward from the previous year's row). Marks any open
  `billing_run_inactive` line as reactivated. Audit `CustomerReactivated` with the years added. Returns the customer and the years added.

### Where Reactivate appears

- **Runs → run details**: a "Made inactive" list for that run with a Reactivate button per customer (already reactivated ones show
  when and by whom).
- **Customers list**: InActive customers get a Reactivate action button (any InActive customer, not only those a run disabled).
- Both ask for confirmation and say what will be added ("Reactivate X? Their 2027 row and bills will be added.").

## Non-goals

- No automatic reactivation when a payment arrives for an InActive customer (can come later).
- No change to how other customers are generated, and no change to previous (read-only) years.

## Left to the builder

Exact layout of the checkbox and the run-details list, following UI_RULES (modal, no page scroll).
