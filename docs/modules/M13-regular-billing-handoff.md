# M13 Regular-customer billing and payments

## Latest owner clarification — current year and historical protection (21 December 2026)

Normal new-customer registration and payments continue in the current EAT year. Registration code is unchanged. There is no current-year membership freeze, snapshot table or migration 019. Annual rollover creates new rows only for active regular customers present in the immediately preceding annual list: 2027 uses 2026, without falling back to 2025 or creating a zero B/F for a missing member. Existing registration rows can still have missing bills completed; reruns remain idempotent.

Regular payments, M-Pesa matching, direct month edits and payment reversals are limited to the current business year. Entered posting/payment dates must also be current-year dates and cannot be future dates. Open-month selectors offer only this year, without older-year fallback. An older unmatched receipt can settle current-year carried debt; its original receipt date is preserved and shown separately from the posting date. Annual B/F already includes older debt recursively through the preceding year's closing balance.

Previous-year generation, opening-balance/charge corrections and reversals are refused by the API, including for Admin; UI actions are hidden or blocked. Historical lists/details/prints remain readable, and historical monthly views retain stored members even if the customer is now inactive. Current/next-year generation and current/future opening corrections retain their existing scope.

A read-only check found three KijaniWaste accounts with 2025 closing balances totalling 4,100 and no 2026 row. They are excluded from direct 2027 rollover; no automatic repair or live financial change was made. Earlier preview counts that included these accounts are historical.

Changes include BillingRules; SqlBillingStore generation/monthly/payment/edit/matching partials; SqlOpeningBalanceStore; current-year payment/month/edit/generation/opening dialogs; shared frontend business-time helper; AnnualCohortTests and CurrentYearPaymentTests. Test-only clocks verify Nairobi year rollover, recursive B/F and older receipt posting, rejection without financial effects, historical membership and normal existing registration coverage.

No new migration for this rule. Migration 018 belongs to the earlier matching implementation; its deployed state was not re-inspected. No deployed write, service restart, commit or push. Owner Development configuration remains preserved. Internal results are recorded in PROGRESS.md; owner UI retesting remains pending.


Owner acceptance (21 December 2026): owner reported "tested continue" and selected M-Pesa receipt matching next. M13 is accepted for progression; individual checklist results and deployment state were not supplied.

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

## Migration 016_desktop_sms_gateway_columns.sql (additive)
- Adds `company_details.UseSmsGatewayApp` and `customer.SmsGatewayAllowed` (`bit NOT NULL DEFAULT 0`, as the desktop's Update002 does), only where missing.
- **Why:** a database last opened by an older desktop build (the restored KijaniWaste) lacked `UseSmsGatewayApp`, so Settings failed with "Invalid column name".

## Migration 017_billing_months_and_edits.sql (additive)
- `regular_payment.paidmonth` (1–12, nullable): the month a payment is for. Older payments are read by the month of their date.
- New permission `billing.edit`, also given to the built-in **User** role (the owner rule: User gets everything except users.manage). Remove it in Users and roles if it is not wanted.
- `regular_month_edit` (EDT- numbers) and `regular_month_edit_effect`: each direct month change with before, after, mode, account, reference, reason, who and when, and every value it changed.
- `money_movement` source kind `CustomerPaymentEdit`, and a `MonthEdit` document counter.

## Owner rules, 21 December 2026
- **A payment is for a month the user picks**, and only a billed month with nothing paid is offered. The amount is a lump sum in that month and is never split.
- **A month is judged by the running balance** (desktop SendSms: months due × charges + B/F − paid). For example, 900 paid in May against charges of 300 covers June and July, so they do not show as skipped. Someone who pays the whole year in January never shows a debt.
- **Direct month change** (double-click, billing.edit): sets the month to the new amount and keeps the difference. A rise is income into the chosen Cash, M-Pesa or bank account; a drop is a correction out of it. A reason is required. A payment whose month was changed later cannot be reversed; change the month instead.

## API
- **Billing year:**
  - `GET /api/billing/preview?year&estateId&flag&skip&take` (billing.read): computed by the server; nothing is written.
  - `POST /api/billing/runs {year}` (billing.generate): allowed for this year or next year; previous years are read-only. It recomputes under the lock, adds only missing rows and bills, and records the run. When there is nothing to add it returns 400 "Nothing to generate".
  - `GET /api/billing/runs` and `GET /api/billing/runs/{id}?search` (billing.read).
  - `GET /api/billing/estate-options` (billing.read).
  - `GET /api/billing/monthly?year&estateId&search&gapsOnly&balance=owing|clear&period=1|3|6|12&all&skip&take` (billing.read): historical stored members (current/future years: active customers only), sorted by estate, house number (letters, then the number in numeric order) and name. Each row has the twelve months, `states` (none, skipped, short, covered, paid, future), `gaps` and `short`. `all=true` returns every matching row (used for print and Excel).
  - `POST /api/billing/monthly/{rowId}/months/{month} {expected, amount, date, mode, accountId, reference, reason}` (billing.edit): returns 409 when the month changed since it was opened.
  - `GET /api/billing/edits/{id}` (billing.read): one month change with its effects.
  - `GET /api/billing/print-header` (billing.read): the company details for printouts.
- **Payments:**
  - `GET /api/billing/customers?search` (billing.read): customers with a balance row and their current balance.
  - `GET /api/billing/payments` and `GET /api/billing/payments/{id}` (billing.read). The detail includes `effects`.
  - `GET /api/billing/customers/{account}/months` (billing.read): the current EAT year with its open months, or empty when none exist.
  - `POST /api/billing/payments` (billing.payments): `year` and `month` are required, and the month must be open.
  - `GET /api/billing/entries?from&to&mode&kind=Payment|Edit&search&account&skip&take` (billing.read): payments and month changes, newest first, with totals by mode (reversed payments not counted). `account=` limits it to one customer (exact account number); the payment history uses it.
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
- **Top menu:** a Syncfusion Menu bar in a Syncfusion AppBar. Customers opens a submenu, and **Billing** inside it has its own submenu: **Month by month**, **Payments**, **Generate a year**, **Runs**. The screen shown and the headings leading to it are highlighted. Below 900px wide the menu folds behind one **Menu** button.
- **Customers › Billing** has no tabs; each section is its own screen (`/customers/billing`, `/customers/billing/payments`, `/customers/billing/generate`, `/customers/billing/runs`; the old `/customers/payment-entries` address redirects):
  - **Month by month** (also the Billing Home card) is a Syncfusion grid. It opens on the current calendar year, also in December (Generate is where next year is prepared):
    - Columns: Name, House, Estate, Tel, Charges, Jan–Dec, Paid, Balance, Skipped. The account number and B/F are hidden on screen but kept in Excel and printouts; the account is searchable.
    - Click a header to sort (Ctrl+click for more columns; house numbers sort as numbers), drag a header to reorder, drag a header edge to resize. The header stays in place while scrolling. Sorting applies to the rows loaded so far.
    - **Group by estate** groups the rows by estate (no other grouping).
    - **Freeze name & house** (on by default) keeps those two columns in view while scrolling sideways on a small screen.
    - Colours: red = skipped while owing; amber = paid less than the charge; pale green = nothing paid but covered by earlier payments; grey dot = before the first billed month.
    - One filter row: year, estate, search, balance (all, with balance, no balance), payment period, "Skipped a month only", Freeze, Group by estate, and the **Actions** menu at the far right. The counts (customers, skipped a month, months due) share one line with the pager and the colour key.
    - The **Actions** menu: **Receive payment**; **Payment history**, **Change charges** and **Opening balance** for the selected row (charges and opening balance need opening-balances.write); **Print**, **Print with months** and **Export to Excel**, which take every matching row; **Refresh**.
    - Double-click a month to change it (billing.edit). Double-click anywhere else on a row to open that customer's **Payment history**: received payments **and month changes** (a month set by double-click, which is how a desk payment is often recorded) newest first with the total; **View / print** opens a payment (what it changed, **Print receipt**, **Reverse**) or a month change (before → after, reason, **Print**); **Print list** prints the history.
  - **Generate:** pick the year, estate and flag; see the totals and flag counts, then the preview table; **Generate** asks for confirmation, then opens the run.
  - **Runs:** the run log; each run opens its customer lines.
- **Customers › Billing › Payments** (Home card "Billing payments"; the payment entries list):
  - Shows regular payments and month changes, newest first.
  - Filters: dates, mode of payment, entry type and search.
  - Shows totals by mode. **Print** and **Excel** take every matching entry, up to 5,000.
  - Double-click an entry to open it: a payment shows **What was updated**, **Print receipt** and **Reverse payment**; a month change shows before → after, the reason and **Print**.
- **Receive payment:** after the customer, choose the year and the month being paid for. Only open months are listed, and no month is chosen for you.
- **Syncfusion license:** the key lives only in `frontend/syncfusion-license.txt`, which git ignores. `npm start`, `npm run build` and `npm run license` run Syncfusion's `syncfusion-license activate`, which reads that file. Without it the grids show Syncfusion's license banner. All Syncfusion packages stay on the same `~36.1.28` version, as their license check requires.
- **Accounts › Income:** date range, account and source filters, total and per-account totals.

## Who gets billed
- A customer whose account date is after the billing year is not billed for that year.

## Searchable dropdowns
- Estates: Billing (Generate, Month by month), Customers filter, the customer form and Opening balances use one searchable estate dropdown (name or code; cards show code and charges).
- **Receive payment** uses a searchable customer dropdown (cards: name, estate · house, phone, account, balance of the latest year), like the invoice customer search.

## Read-only check on KijaniWaste (live 2026 data)
- **A 2027 preview** would list 1,302 customers: 16 with credit carried, 53 who paid nothing, 3 with no 2026 row. Total B/F would be about 5.09 million.
- **A 2026 preview** would offer the missing bills for 205 customers added during 2026.
- **Speed:** the preview queries take about 0.3 s.

## Verification
- 21 December 2026 (EAT):
  - Later the same day: payment history now reads `GET /api/billing/entries?account=` (payments and month changes; found because a 5,000 recorded as a December month change for one KijaniWaste customer did not show) with test OneCustomersHistoryListsTheirPaymentsAndMonthChangesOnly (RED, then GREEN); the payments-list `account=` filter was removed again. Syncfusion Menu bar and AppBar, Billing submenu instead of tabs, layout changes. Full suite 148 of 148, 0 test databases left. Frontend build passed; checked in Edge against the built app with a stubbed API (menu, submenus, highlight, hamburger, month by month layout, payment history dialog), not against live data.
  - Backend: 147 of 147 tests passed and 0 test databases remained. This includes 9 BillingMonthTests: month choice, open months, running-balance states and sort order, edits and their permission, reversal after an edit, entries and the print header.
  - Frontend: the development build passed. Nothing was checked in a browser.
  - Migrations 016 and 017 apply when the Development API restarts.
- Earlier: 138 of 138 tests passed; migration 014 was applied to both tenants.

## Owner checklist (test in tenant-b first; tenant-a holds real data)
1. **Preview:** Billing › Generate, year 2027. Read the flags, and filter by estate and by flag.
2. **Generate:** generate 2027 and open the run. Generate again: it should say "Nothing to generate for 2027".
3. **Receive:** Billing › Month by month › Receive payment (choose the month) once by Cash, once by M-Pesa and once by Bank transfer. Open each payment and read "What was updated". Then check Accounts › Money accounts.
4. **Year protection:** pay into the current year after next year exists; next-year B/F should drop by that amount. Reverse the current-year payment and see it restored. Previous-year payment/edit/reversal/generation/opening/charge changes must be refused.
5. **Refusals:** a payment of 500.50, a future date, a repeated M-Pesa code, and a date in a year that is not generated should all be refused.
6. **Income:** Accounts › Income should show regular and invoice payments.
7. **Lump sum:** pay 3 × charges for one month; the next two months should show pale green (covered), not red.
8. **Change a month:** double-click a month, raise it, and give a reason. Check Billing › Payments (+ amount, mode), Money accounts and the edit's "What was updated". Then lower it and check the correction.
9. **Small screen:** narrow the window; Name and House stay in view. Turn **Freeze name & house** off and on.
   Sort by House and by Balance, drag a column to a new place, resize one, and tick **Group by estate**.
10. **Print and Excel:** Print, Print with months and Excel on Month by month; Print, Excel and Print receipt on Billing › Payments.
    Select a customer, choose Actions › Payment history: payments and month changes are both listed. Open each, print, then Print list.
12. **Menu:** Customers › Billing › each of the four screens; the current one is highlighted. Narrow the window below 900px and use the **Menu** button.
11. **Desktop:** open the same customer in the desktop app and check that its balance and statement match.
