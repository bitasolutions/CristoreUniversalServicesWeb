# M04 — Customers handoff

Customers follow-up (21 December 2026): Syncfusion grid with column reordering, single-column sorting across server-paged data and Estate-only grouping implemented; shared 15-row More, filters, highlighting and dialogs retained. Focused customer backend checks **12/12 passed**, including sorting/paging/grouping and invalid sort rejection. Solution build **0 warnings/errors**; strict frontend TypeScript check and development build passed (five existing font @import warnings). No migration or deployed writes/restart. Await owner retest using modules/M04-customers-syncfusion-handoff.md; no next module started.

Status: **Ready for owner manual UI testing.** Backend internally verified. No owner result recorded yet. Source trace, defects, live-data checks and owner decisions are in M04-customers-plan.md.

## What changed

**API on canonical dbo.customer.** It replaces the prototype customer endpoints; the app.Customers/app.OpeningBalances tables stay untouched.

| Endpoint | Permission |
|---|---|
| `GET /api/customers?search=&status=&skip=&take=` (server-side search and paging, newest first, total count) | customers.read |
| `GET /api/customers/{id}` | customers.read |
| `GET /api/customers/defaults` (next account, indicative only; today; default first payment month from company_details) | customers.write |
| `GET /api/customers/estate-options` (no estates.read needed) | customers.write |
| `POST /api/customers` and `PUT /api/customers/{id}` | customers.write + CSRF |

Admin needs no grants.

**Create (desktop parity, one transaction):**
- Account is `CA{system_code.customer_acc}` (then advanced). House code is the estate code + RIGHT(Start No, 3) (then advanced). The customer row is inserted.
- An `OB/{account}` opening statement line is written (IsOpeningAcc=1).
- For Cash + Monthly only, this year's balance row: the months before the first payment month are entered as `charges × (FP−1)` in month FP−1, and the opening/bf/cbalance fields are 0, all as the desktop does.
- If any step fails, nothing is saved.

**Edit:**
- The house code is kept. Moving to another estate assigns that estate's next number (owner decision).
- The first payment month is saved as chosen.
- The account and opening balance cannot be changed.
- A stale edit returns 409 with "Load latest values".
- Unchanged legacy values (category "Invoice", missing payment period or M-Pesa name) load correctly. As in the desktop, saving requires an M-Pesa name and a payment type.

**Validation:** desktop order (name → M-Pesa name → tel → payment type → status → category → first payment month), plus:
- column limits, with Tel max 10 characters;
- Tel unique, with a clear message instead of an SQL error;
- estate required to create (the desktop crashed mid-save without one);
- charges ≥ 0 and amounts with 2 decimals.

**Audit:** `CustomerCreated` (with the opening line and balance row details) and `CustomerUpdated` (before/after).

**Tenant migration** `database/universal/005_customer_runtime_access.sql` (guarded, additive) grants app_runtime only these rights, and no DELETE anywhere:
- customer: SELECT/INSERT/UPDATE;
- customer_statement: INSERT;
- balance: SELECT/INSERT/UPDATE;
- system_code: SELECT/UPDATE;
- company_details: SELECT.

**UI:**
- The Customers card on Home and a Customers link in the top menu.
- The list has search (debounced, server-side), a status filter, Refresh, New customer, and the 15-row pager that loads more from the server. The wide table has a sticky header and scrolls internally.
- Edit (or View without write access) opens from the button or by double-click.
- The wide modal follows the desktop field order, with "Same as name" for the M-Pesa name. Charges default from the chosen estate for new customers.
- After create, a message shows the assigned account and house code. Cancel asks before discarding entries; the backdrop does nothing.

The shared dialog gained an optional wide size. The unrouted prototype screen keeps local copies of its retired types.

## Internal verification (18 December 2026)

- **Backend suite:** 66 passed, 0 failed, 0 skipped, on new isolated SQL Server 2014 databases with synthetic copies of the canonical customer, customer_statement, balance, system_code and company_details definitions.
- **7 new CustomerTests cover:**
  - full create parity (numbering, statement line, balance prepaid month, audit);
  - Credit, non-monthly and January cases;
  - every validation message;
  - edit keeping the house code and opening balance, estate move numbering, stale 409 and 404;
  - legacy rows;
  - search, paging, status and literal `%`;
  - grants (including estate options without estates.read);
  - the runtime role being unable to delete or rewrite statements;
  - complete rollback when the last step fails.
- **Removed:** 3 prototype customer tests; their goals are covered by the canonical tests above.
- **Builds:** solution build 0 warnings / 0 errors. Angular `ngc` passed. The production build had no warnings (initial 386.47 kB, customers lazy chunk 24.43 kB), in a temporary output folder.
- **Not done:** no browser/UI automation, no deployed database writes, no process restart.

## Start for testing

Done: the owner-approved restart stopped PID 18492 and started the new API (PID 43048), which applied 005 to tenant-a and tenant-b. No customer data changed (2,104 customers each; next account still CA103349).

**Live-data warning:** creating a customer in tenant-a (universal) writes **real** customer, statement and balance rows and advances the real account number (next CA103349). **Test creates in tenant-b**, which is a full copy (2,104 customers). Editing in tenant-a changes live customers.

## Owner manual checklist

| Check | Expected result | Owner result |
|---|---|---|
| Home/menu with customers.read, customers.write, neither, Admin | Card/link and Edit vs View follow access | Pending |
| Open Customers (tenant-b) | Newest first; "15 of 2104"; More loads the next 15; table scrolls internally | Pending |
| Search name / M-Pesa name / phone / account / house code; status filter | Server results and total update; pager resets; no-match message | Pending |
| New customer: defaults | Account shows next CA number; today's dates; first payment month = next month; Active/Cash/Monthly | Pending |
| Choose estate | Charges fill from the estate; description shows "estate code + next number" | Pending |
| Save (Cash, Monthly, opening e.g. 500, FP two months ahead) | Message with account + house code; desktop shows the customer, OB line 500 and this year's balance row with the prepaid month | Pending |
| Credit customer | OB line created; no balance row | Pending |
| Missing fields, Tel > 10, duplicate Tel, no estate | Clear messages in the dialog; entries kept; nothing saved | Pending |
| Edit name/charges/first month | House code unchanged (desktop used to break it); opening balance read-only | Pending |
| Edit: change estate | New house code from the new estate; that estate's Start No +1 | Pending |
| Stale edit (change in desktop/another tab, then save) | Conflict + "Load latest values"; newer data kept | Pending |
| Legacy customer with blank M-Pesa name | Opens; Save asks for M-Pesa name (desktop rule) | Pending |
| Cancel with/without changes, Escape, backdrop | No save; discard confirmation only when changed | Pending |
| Narrow / short / zoom / long names | No page scroll; modal body scrolls; buttons reachable | Pending |
| Desktop afterwards | Web-created customer bills and matches M-Pesa payments like a desktop-created one | Pending |

## Owner changes, 19 December 2026 (M04.1)

- **List:**
  - Columns: Name, Tel, Estate, House no., House code, Account date, Period, Status, Charges, Opening bal. Account and M-Pesa name are hidden; both can still be searched, and M-Pesa name is still in the form.
  - Rows with charges 0 are highlighted amber ("No charges set").
  - Filters: estate, then house no. (enabled once an estate is picked; prefix match). Status defaults to Active.
  - Sort: estate, house no., house code. Blank house nos. and customers without an estate come last.
  - Empty cells show `-`; the row action is an icon.
- **Form:**
  - Estates are listed by name only.
  - Required fields are marked with *, including Tel number, which the browser and the server both require.
  - Account date and Last pay date default to today: the device date at once, then the server date.
- **New account date:** must be between 1 January of the current year and today (server Nairobi date). Edits apply this only when the date changes, so older customers stay editable.
- **Tel numbers:**
  - A tel or second tel already used by any other customer, as tel or second tel, is refused. The two numbers must also differ.
  - Each number is checked when you leave the field, naming the customer who uses it. The server checks again on save.
  - Edits check only numbers that changed, so the 2 existing customers who share a second tel stay editable.
- **First payment month:** unchanged. It defaults to the coming month, or to the current month when the company setting "Current month as start month" is on (owner kept the setting).
- **Endpoints:**
  - `GET /api/customers?estateId&houseNo`.
  - `GET /api/customers/phone-check?number&exceptId` (customers.write).
  - `/api/customers/estate-options` now needs only customers.read (for the filter).
  - No migration.
- **Dialogs (all modules):** X at the top right; Save and add another on the bottom left; Save, then a red Cancel.

| Check | Expected result | Owner result |
|---|---|---|
| Open Customers | Active only; sorted by estate, then house no.; columns start Name, Tel; no Account or M-Pesa name column; charges 0 rows highlighted; empty cells show - | Pending |
| Pick an estate, then type a house no. | House no. box enables only with an estate; results narrow; clearing the estate clears it | Pending |
| New customer | Account date and Last pay date show today; estates by name only; required fields marked * | Pending |
| New customer with a 2025 account date, or a future date | Field message; the server refuses too; nothing saved | Pending |
| New customer without a tel | Tel number highlighted; nothing saved | Pending |
| Type a tel used by another customer (as tel or second tel), leave the field | "Already used by customer CA… (NAME)"; saving is refused | Pending |
| Same number in tel and second tel | "Must differ from the tel number." | Pending |
| Edit an old customer (e.g. 2022 account date) without touching date or tels | Saves normally | Pending |
| Any dialog: X, Save and add another, Save, Cancel | X closes like Cancel; Save and add another on the left; Cancel red, after Save | Pending |

## Known limits

- Excel upload/import/export/template is a later part (owner decision).
- FindCustomer (lookup dialog used by other desktop screens) is not ported.
- No repair of the 699 existing bare house codes or the 51 duplicates (needs a separate approved data task).
- Statement comment time uses the server's Nairobi time with the account date.
- The prototype opening-balance view is gone with the prototype endpoints; M05 ports the canonical opening balances.
