# M05 — Opening balances handoff

Status: **Ready for owner manual UI testing.** Backend internally verified. No owner result recorded yet. The source trace, live-data checks, owner decisions and the implementation interpretation are in M05-opening-balances-plan.md.

## What changed

**API on canonical dbo.balance**, one year row at a time (id = idbalance).

| Endpoint | Permission |
|---|---|
| `GET /api/opening-balances/years` (distinct years, newest first) | opening-balances.read |
| `GET /api/opening-balances/estate-options` (no estates.read needed) | opening-balances.read |
| `GET /api/opening-balances?year=&search=&estateId=&skip=&take=` (search: name, account, house code; server-side paging by account) | opening-balances.read |
| `GET /api/opening-balances/{id}` (adds the OB line amount/bill year and the account's first/last balance years) | opening-balances.read |
| `PUT /api/opening-balances/{id}/opening` and `PUT /api/opening-balances/{id}/charges` | **opening-balances.write** (new) + CSRF |

Admin needs no grants.

**Opening mode** (desktop CustomerOpeningBalance, opening):
- Validation: annual balance and balance forward entered; charges > 0; 2 decimals; column limits; reason of 5–500 characters.
- One transaction on the selected year row: `cbalance = annual`, `bf`, `charges`, `openingbalance = annual + bf`.
- OB line handling:
  - Its amount becomes the new bf when the line's bill year is the selected year.
  - If the line is missing, one is inserted (IsOpeningAcc=1) when the selected year is the account's first year.
  - Otherwise the line is left unchanged.

**Charges mode** (desktop, charges):
- On the selected year row: `charges`, and `cbalance = charges × 12 − (months paid − bf)`.
- `customer.charges` is updated only when the selected year is the account's latest year.

**Both modes:**
- A row-level stale check (charges, bf, opening, cbalance, months paid) returns 409 with "Load latest values".
- Rows without a customer are refused.
- Audit `OpeningBalanceChanged` / `BalanceChargesChanged` (EntityType Balance) records the reason, before/after values, and the statement or customer action taken.

**Tenant migration** `database/universal/006_opening_balances_access.sql` (additive, replay-safe):
- Adds `opening-balances.write`. It re-creates the CK_Permission CHECK with the previous values plus the new one (widening only).
- Grants app_runtime `SELECT` and **column-level** `UPDATE (amount)` on dbo.customer_statement. `paid`, memo and all other statement columns stay non-updatable, and there is still no DELETE anywhere.
- balance/customer rights come from 005.

**UI:**
- The Opening balances card on Home (it was previously unavailable) and a top-menu link.
- The screen has a year selector (newest year preselected), debounced search, an estate filter, Refresh and the 15-row server pager. The table scrolls internally with a sticky header.
- Users with write access get "Opening" and "Charges" row buttons. Each opens a modal that first reloads the latest row. The modal shows the current values, the inputs, the desktop helper (charges × month, or × 12) and live previews of the new opening balance or current balance. A note says exactly what happens to the OB line or the customer charge. A reason is required.
- Cancel asks before discarding changes; the backdrop does nothing.

## Internal verification (19 December 2026)

- **Backend suite:** 71 passed, 0 failed, 0 skipped, on new isolated SQL Server 2014 databases (synthetic copies of the desktop tables).
- **5 new OpeningBalanceTests cover:**
  - the selected-year-only update with the line amount set, paid untouched, and an audit with the trimmed reason;
  - line insert only for the first year, with nothing for a later year and an unchanged line for another bill year;
  - the charges formula for an old year vs the latest year (customer charge);
  - validation (reason, missing annual, charges 0, 3 decimals), stale 409 for both modes, 404, the orphan-row refusal, years/search/estate/year filters, and a missing year → 400;
  - grants (read vs write, estate options), the widened CHECK accepting the new permission and rejecting unknown ones, and the runtime role able to update only `amount`, with no paid/memo update or delete.
- **Existing test adjusted:** the M04 runtime-role test now accepts SQL error 230 (column permission denied) as well as 229.
- **Builds:** solution build 0 warnings / 0 errors. The Angular production build had no warnings (opening-balances lazy chunk 20.84 kB), in a temporary output folder.
- **Not done:** no browser/UI automation, no deployed database writes, no process restart. **Migration 006 is not yet applied to tenant-a or tenant-b.** It is applied when the Development API is restarted on the new build (owner approval needed).

## Live-data warning

Every save in tenant-a (universal) changes **real** balance rows, and possibly the real OB statement line or customer charge. **Test in tenant-b**, which is a full copy (5 years of balance rows).

## Owner manual checklist

| Check | Expected result | Owner result |
|---|---|---|
| Home/menu with opening-balances.read, + write, neither, Admin | Card/link appear with read; buttons only with write/Admin | Pending |
| Open Opening balances (tenant-b) | Newest year selected; "15 of N"; More loads more; table scrolls internally | Pending |
| Change year; search name/account/house code; estate filter | Results and total follow; pager resets; no-match message | Pending |
| Opening on a row whose OB line is in that year | Note says the OB line amount will be set; after save, the row shows new bf/opening/current; desktop statement shows the new OB amount (paid unchanged) | Pending |
| Opening on a later year of the same account | Note says the OB line is not changed; only that year changes; other years untouched in the desktop GeneralList | Pending |
| Calculate helper | Annual = charges × chosen month number (or × 12) | Pending |
| Charges on the latest year | New current balance preview matches the saved value; the customer's charge changes (Customers screen) | Pending |
| Charges on an older year | Only that year changes; the customer's charge unchanged | Pending |
| Missing reason / charges 0 / empty bf | Clear messages; nothing saved | Pending |
| Stale edit (change the row in the desktop, then save) | Conflict + "Load latest values" | Pending |
| Cancel with/without changes, Escape, backdrop | No save; confirmation only when changed | Pending |
| Narrow / short / zoom | No page scroll; modal body scrolls; buttons reachable | Pending |

## Known limits

- The rest of GeneralList (payment entry by cell, yearly rollover, billing, printing/export, the peter-only "remove all data") is not ported.
- No audit-history viewer yet; audit rows are in app.AuditEvents.
- `customer.currentbalance` is not adjusted (desktop parity).
