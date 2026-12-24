# Dashboard Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** An admin-only Dashboard screen (tiles, billed-vs-collected chart, needs-attention list, collections by estate with Excel) built from existing data.

**Architecture:** One read-only endpoint `GET /api/dashboard` backed by a new partial `SqlBillingStore.Dashboard.cs`. It reuses `MonthlyCte` (Who owes) and the `paidtoday` collections source, so its figures match those reports. An Angular standalone screen draws CSS bars; no chart package is added. Admin access is enforced on the server with an `admin` policy and in the client with an `adminGuard` and an admin-only menu item.

**Tech Stack:** .NET 10 minimal API, Dapper, SQL Server 2014; Angular 22 zoneless signals, Tailwind 4.

**Spec:** docs/superpowers/specs/2026-12-24-dashboard-design.md

## Global Constraints

- Admins only: the API returns 403 to every non-admin, even one holding every permission. No new permission is added.
- Read-only: no migration and no new table.
- Times and dates are in EAT, via `BusinessTime`.
- No page scroll; the screen must fit at 1366×768. Colours are the top bar's navy (`#0b1f3a`) and blue (`#2563eb`); a collection rate below 85% is shown in amber.
- The protected `peter` account (`IsProtectedAdministrator=1`) is never counted.
- SQL Server 2014 syntax only.

## Review Focus

1. Estate filter: every estate-scoped figure (tiles except M-Pesa, chart, attention "charges 0", table) uses only that estate. Test: DashboardFiguresMatchTheReports seeds a second estate and asserts it is excluded.
2. A future month or year (billing not started) → zeros, not errors or negative balances. Test: FutureMonthShowsZeros.
3. A non-admin holding every permission → 403 on both the dashboard and the export. Test: OnlyAdminsOpenTheDashboard.
4. Previous-year selection: outstanding uses that year's full 12 months (`upTo` rule of Who owes). Covered by reusing `MonthlyCte` with the Who owes `upTo` rule; asserted in DashboardFiguresMatchTheReports via a 2030 row.
5. Bad input (month 13, an unknown estate) → 400 with a message. Test: BadFiltersAreRefused.

---

### Task 1: Dashboard API

**Files:**
- Create: `src/CristoreServicesManagement.Contracts/Dashboard.cs`
- Create: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlBillingStore.Dashboard.cs`
- Modify: `src/CristoreServicesManagement.Application/IApplicationStore.cs` (new `IDashboardStore`)
- Modify: `src/CristoreServicesManagement.Api/Program.cs` (DI, `GET /api/dashboard`, `GET /api/dashboard/estates/export`, both `.RequireAuthorization("admin")`)
- Test: `tests/CristoreServicesManagement.Tests/DashboardTests.cs`

**Interfaces (produces):**
- `IDashboardStore.Dashboard(int? year, int? month, int? estateId, CancellationToken ct) → Task<DashboardView>`. Year and month default to today (EAT).
- `DashboardView(int Year, int Month, DateTime UpdatedEat, int? EstateId, string? EstateName, DashboardTiles Tiles, IReadOnlyList<DashboardMonth> Months, IReadOnlyList<DashboardAttention> Attention, IReadOnlyList<DashboardEstateRow> Estates, DashboardEstateRow Total)`
- `DashboardTiles(int ActiveCustomers, int NewThisMonth, int InactiveCustomers, decimal Billed, decimal Collected, decimal Outstanding, int OwingCustomers, decimal MpesaToday, int MpesaTodayCount, int MpesaUnmatchedToday)`
- `DashboardMonth(int Month, decimal Billed, decimal Collected)`: always 12 rows.
- `DashboardAttention(string Key, int Count, string Text)`: keys `mpesa-unmatched`, `zero-charges`, `estate-no-charges`, `must-change-password`, `sms-key`. Rows with a count of 0 are left out.
- `DashboardEstateRow(int? EstateId, string Name, int Customers, decimal Billed, decimal Collected, decimal Outstanding)`

**Definitions (from the spec):**
- **Billed in month m:** Σ `balance.charges` over the year's rows, using MonthlyCte's population (active customers in the current year) where StartingMonth ≤ m. Months after today in the current year count 0.
- **Collected in month m:** Σ `paidtoday.amount` with `entrydate` in that month, joined to the customer's estate.
- **Outstanding / OwingCustomers:** Σ and count of `Balance > 0` from MonthlyCte, with `upTo` set as in Who owes (12 for a past year, the selected month for the current year, 0 for a future year).
- **Active, inactive and new:** counted from `customer.status`; "new" means `account_date` falls in the selected month.
- **M-Pesa today:** `mpesa_details` with `entry_date` = today (EAT). Unmatched means `status <> 1`. Not filtered by estate.
- **Attention rows:**
  - `zero-charges`: active customers with a balance row this year whose charges = 0.
  - `estate-no-charges`: `estate.charges` is 0 or NULL. The text names up to 3 estates.
  - `must-change-password`: `app.Users` with `MustChangePassword=1 AND IsProtectedAdministrator=0`.
  - `sms-key`: `tblsmssettings.apikey` is blank or missing (count 1).
- **Validation:** month outside 1–12 → "Choose a month from 1 to 12."; year outside 2000–2100 → "Choose a year between 2000 and 2100."; unknown estate → "The selected estate does not exist." All three are ArgumentException, which returns 400.

- [ ] **Step 1: Write the failing tests.** The clock is fixed at 2031-03-15 10:00 EAT; a fresh estate E and a second estate F are seeded.
  - `DashboardFiguresMatchTheReports`. Seed in E:
    - customer A: 100/month, starting month 1, bf 50, paid 120 credited to January;
    - customer B: 200/month, starting month 3;
    - an inactive customer;
    - `paidtoday` rows: 120 in Jan 2031 and 300 in Mar 2031 for A;
    - a row in F: 999 in Mar.
    With `estateId=E&year=2031&month=3`, assert:
    - Months[0] = (1, 100, 120) and Months[2] = (3, 300, 300); Months[3..] billed 0;
    - tiles Billed 300, Collected 300, Outstanding = A (50+300−120 = 230) + B (200) = 430, OwingCustomers 2, ActiveCustomers 2, InactiveCustomers 1;
    - Estates has a single row for E, and Total equals it.
    Plus a 2030 row for A (100/month, bf 0, paid 0): `year=2030&month=6` gives Outstanding 1200 for A.
  - `FutureMonthShowsZeros`: `year=2032&month=1` → Billed 0, Outstanding 0, no exception.
  - `AttentionListsWhatNeedsFixing`:
    - an active customer with charges 0 → `zero-charges` count 1 (with the estate filter);
    - an estate with charges 0 → `estate-no-charges` is present and its text contains that name;
    - an M-Pesa row today with status 0 → `mpesa-unmatched` ≥ 1;
    - a `must-change-password` count equal to the SQL count that excludes protected administrators.
  - `OnlyAdminsOpenTheDashboard`: a user holding every permission (Permissions.All) gets 403 on both URLs; an admin gets 200; the export is xlsx and contains E's name.
  - `BadFiltersAreRefused`: month=13 → 400; estateId=999999 → 400.
- [ ] **Step 2: Run** `t.sh "DashboardTests"`. Expected: FAIL (compile errors: types missing).
- [ ] **Step 3: Implement** the contracts, the interface, `SqlBillingStore : IDashboardStore` (partial `Dashboard.cs`), the DI registration (same instance pattern as IBillingStore), the `admin` policy (already present), and the two endpoints. The export lists columns Estate, Customers, Billed, Collected, Collection rate %, Outstanding, plus the total row.
- [ ] **Step 4: Run** `t.sh "DashboardTests|WhoOwes|Collections"`. Expected: PASS, leftover=0.
- [ ] **Step 5: Commit** `feat(dashboard): admin dashboard API and Excel export`.

### Task 2: Dashboard screen

**Files:**
- Create: `frontend/src/app/features/dashboard/dashboard.component.ts`
- Create: `frontend/src/app/features/dashboard/dashboard.service.ts`
- Modify:
  - `frontend/src/app/api.ts` (the types)
  - `frontend/src/app/app.routes.ts` (`dashboard`, with `[sessionGuard, adminGuard]`)
  - `frontend/src/app/core/session.guard.ts` (`adminGuard`)
  - `frontend/src/app/app.ts` (a NavItem `admin?: boolean`; Dashboard after Home)
  - `frontend/src/app/shared/icon.component.ts` (a `dashboard` icon)

**Interfaces (consumes):** Task 1's JSON, in camelCase.

- [ ] **Step 1:** Build the screen to the mockup.
  - Header: title, "Updated …", and month (select of this year's months plus last year), estate select, Refresh.
  - Four tiles.
  - Chart card: CSS bars, 12 months, `title` tooltips with exact figures, y-axis labels.
  - Attention card: rows link with `routerLink`.
  - Estate table: rate bar, amber below 85%; dashes for estates without customers; total row; "Export to Excel".
  - The screen scrolls inside its panel only.
- [ ] **Step 2:** Run strict `tsc` and the dev build. Expected: clean.
- [ ] **Step 3:** Browser QA with a stubbed API at 1366×768 and 1920×1080, as admin and as a user.
  - Admin: the screen renders, the document does not scroll, no console errors.
  - User: no Dashboard menu item, and `/dashboard` redirects to Home.
  - Read the screenshots.
- [ ] **Step 4: Commit** `feat(dashboard): admin dashboard screen`.

### Task 3: Handoff

- [ ] Write `docs/modules/M23-dashboard-handoff.md`. Update `PROGRESS.md`: a new Latest entry for M23, and M22 renamed to Previous. Run the full suite and record the counts. Commit `docs(M23): dashboard handoff`.
