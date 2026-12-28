# Generate a year: exclude unpaid and reactivate — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** An opt-in "exclude" box on Generate a year that skips and sets InActive the customers with no payment in 12 months who owe, a record of who each run made inactive, and a Reactivate action that sets a customer Active and adds the year rows and bills they missed.

**Architecture:** The rule lives in `BillingRules` (a new flag) and `SqlBillingStore.Candidates` (12-month payment total). Generate writes `billing_run_inactive` lines (new migration 030). Reactivate lives in `SqlBillingStore` so it reuses the row-and-bills SQL Generate uses, exposed as `POST /api/customers/{id}/reactivate`.

**Tech Stack:** .NET 10 minimal API, Dapper, SQL Server 2014, Angular 22 signals, Tailwind 4, xUnit internal SQL tests.

**Spec:** docs/superpowers/specs/2026-12-28-year-exclude-unpaid-design.md

## Global Constraints

- Flag text exactly `No payment 12 months`; checkbox text exactly `Exclude customers with no payment in 12 months who owe (they become InActive)`.
- Status values are exactly `Active` / `InActive` (`CustomerRules.Statuses`).
- "No payment" = net `customer_statement.paid` with `statementcomment='Payment'` and `[date]` in (business today − 1 year, business today] is ≤ 0, and new B/F > 0, and only for customers the run would create a new row for.
- Migration is new, numbered, additive, replay-safe: `database/universal/030_billing_run_inactive.sql`; update `database/baseline/expected-dbo-schema.txt` (binary sort, `|` after letters) and the test fixture.
- Reactivate needs `customers.write`; Generate keeps `billing.generate`; the inactive list needs `billing.read`.
- UI: modal confirmations, no page scroll, times in EAT. Never touch `frontend/src/app/features/customers/customer-dialog.component.ts` (someone else's uncommitted change).

## Review Focus

1. A payment and its reversal within the 12 months net to zero → the customer counts as not paying (test in Task 1).
2. A customer with credit (new B/F ≤ 0) and no payment is never excluded (test in Task 1).
3. Box unticked → nobody is made inactive even if flagged (test in Task 1).
4. Reactivating a customer that is already Active → 409, nothing changes (test in Task 2).
5. Reactivate twice-run years in order: rows for the current and next year are added oldest first so the next year's B/F comes from the row just added (test in Task 2).

---

### Task 1: Flag, exclusion in preview and generate, run's inactive list

**Files:**
- Create: `database/universal/030_billing_run_inactive.sql`, `tests/CristoreServicesManagement.Tests/YearExcludeTests.cs`
- Modify: `src/CristoreServicesManagement.Domain/BillingRules.cs`, `src/CristoreServicesManagement.Contracts/Models.cs`, `src/CristoreServicesManagement.Application/IApplicationStore.cs`, `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlBillingStore.cs`, `src/CristoreServicesManagement.Api/Program.cs`, `tests/CristoreServicesManagement.Tests/IsolatedTenantDatabases.cs`, `database/baseline/expected-dbo-schema.txt`

**Interfaces:**
- Produces:
  - `BillingRules.NoRecentPayment = "No payment 12 months"`, in `AllFlags`; `Flags(bool previousYearFound, decimal newBf, decimal prevReceived, bool rowExists, bool noRecentPayment = false)` adds it when `!rowExists && previousYearFound && newBf > 0 && noRecentPayment`.
  - `BillingRunInput(int Year, bool ExcludeUnpaid = false)`; `BillingPreview(..., int ToInactivate = 0)` (appended); `BillingRunView(..., int Inactivated = 0)` (appended).
  - `BillingRunInactiveLine(int? CustomerId, string Account, string Name, decimal NewBf, string Status, DateTime? ReactivatedUtc, string? ReactivatedBy)`, `BillingRunInactivePage(IReadOnlyList<BillingRunInactiveLine> Items, int Total)`.
  - `IBillingStore.Preview(int year, int? estateId, string? flag, bool excludeUnpaid, int skip, int take, ct)`; `IBillingStore.RunInactive(int id, int skip, int take, ct) → BillingRunInactivePage?`.
  - `GET /api/billing/preview?...&excludeUnpaid=true`; `GET /api/billing/runs/{id}/inactive` (billing.read).
  - Table `dbo.billing_run_inactive(id int identity PK, runid int FK billing_run, account varchar(45) NOT NULL, newbf decimal(10,2) NOT NULL, reactivatedutc datetime2 NULL, reactivatedby nvarchar(45) NULL)`, index `(runid, id)` and `(account)`; grant SELECT, INSERT and UPDATE(reactivatedutc, reactivatedby) to app_runtime.

- [ ] **Step 1: Write the failing tests** in `YearExcludeTests.cs`. Host with a fixed clock (`new TenantApiHost(databases){ Clock = clock }`, today 2031-06-15 EAT) so year 2031 is writable and only this file's customers have 2030 rows. Customers in a fresh estate, 2030 rows via `M13.Row`, payments as `customer_statement` lines `statementcomment='Payment'`.
  - `NoPaymentAndOwingIsFlaggedOthersAreNot`: owing+no payment → flag; owing+paid 2030-09-01 → no flag; credit (bf −1000, no payment) → no flag; payment 2030-09-01 plus its reversal (−same) → flag; payment 2030-06-01 (older than 12 months) → flag.
  - `TickedBoxLeavesThemOutOfTotalsAndCountsThem`: preview with `excludeUnpaid=true` → `Customers`, `BillLines`, `TotalBf` exclude flagged, `ToInactivate` = flagged count, lines still listed; unticked → `ToInactivate == 0`, totals include them.
  - `GenerateWithBoxMakesThemInactiveWithoutRowsAndListsThem`: generate `ExcludeUnpaid=true` → flagged customer status `InActive`, no 2031 row, no 2031 bills; others get rows; `run.Inactivated == 1`; `GET runs/{id}/inactive` lists it with Status `InActive`, NewBf, ReactivatedUtc null.
  - `GenerateWithoutBoxChangesNobodysStatus`.
  - `MigrationAddsTableAndReplays` (table exists, replay keeps table count).
- [ ] **Step 2: Run** `bash $S/t.sh "FullyQualifiedName~YearExcludeTests"` — Expected: build errors / FAIL (no flag, no endpoint).
- [ ] **Step 3: Implement** migration, fixture line, flag, `Candidates(c, tx, year, today, ct, account = null)` with an OUTER APPLY of the 12-month payment total, preview totals, generate split (UPDATE status only where still `Active`; INSERT `billing_run_inactive`; run count excludes them; nothing to do at all → existing "Nothing to generate" error), `Inactivated` via subquery in `RunSelect`, audit gains `inactivated`, the inactive list endpoint, the schema snapshot.
- [ ] **Step 4: Run** the same filter plus `BillingTests|BaselineSchemaTests` — Expected: all pass, leftover=0.
- [ ] **Step 5: Commit** `feat(billing): exclude customers with no payment in 12 months from a year and mark them InActive`.

### Task 2: Reactivate

**Files:**
- Modify: `IApplicationStore.cs`, `Models.cs`, `SqlBillingStore.cs`, `Program.cs`; Test: `YearExcludeTests.cs`

**Interfaces:**
- Consumes: Task 1's `Candidates(..., account)`, `billing_run_inactive`.
- Produces: `CustomerReactivation(int CustomerId, string Account, IReadOnlyList<int> YearsAdded)`; `IBillingStore.Reactivate(int customerId, Actor actor, ct) → CustomerReactivation?` (null = not found); `POST /api/customers/{id:int}/reactivate` (customers.write) → 200 / 404 / 409.

- [ ] **Step 1: Write the failing tests**:
  - `ReactivateSetsActiveAddsTheMissedYearAndMarksTheLine`: after Task 1's generate, reactivate → status `Active`, `YearsAdded == [2031]`, a 2031 row with B/F equal to the run line's NewBf and 12 bills, inactive line has ReactivatedUtc and ReactivatedBy.
  - `ReactivatingAnActiveCustomerIs409`.
  - `ReactivateAddsYearsOldestFirst`: runs exist for 2031 and 2032 (clock in December 2031), customer made inactive in the 2031 run → reactivate adds 2031 then 2032, the 2032 B/F computed from the new 2031 row.
  - `ReactivateWithoutCustomersWriteIs403`.
- [ ] **Step 2: Run** — Expected: FAIL (404 route missing).
- [ ] **Step 3: Implement**: one transaction with `BillingLock`; customer row locked; status must be `InActive` (else `ConcurrencyConflictException("The customer is already active.")`); set `Active`; for each `DISTINCT [year] FROM billing_run WHERE [year] >= business year ORDER BY [year]`, take `Candidates(..., account)` and write it with the row-and-bills SQL extracted from Generate into one helper (Generate also uses it); mark open inactive lines; audit `CustomerReactivated {account, years}`.
- [ ] **Step 4: Run** `YearExcludeTests|BillingTests` — Expected: pass, leftover=0.
- [ ] **Step 5: Commit** `feat(customers): reactivate an inactive customer and add the year they missed`.

### Task 3: Screens

**Files:**
- Modify: `frontend/src/app/features/billing/billing.service.ts`, `generate-tab.component.ts`, `run-dialog.component.ts`, `frontend/src/app/features/customers/customers.service.ts`, `customers.component.ts`

**Interfaces:**
- Consumes: Task 1–2 endpoints and records (camelCase).

- [ ] **Step 1:** Generate tab: the checkbox (off by default, resets nothing else); preview call passes `excludeUnpaid`; summary shows `To be made inactive: N` (red) when ticked; flagged lines show the flag in red and, when ticked, Bills `-`; confirm text adds "`N` customers with no payment in 12 months who owe will be set to InActive and get no {year} bills."; `generate` posts `{ year, excludeUnpaid }`; notice adds "`N` made inactive".
- [ ] **Step 2:** Run dialog: when `run.inactivated > 0`, a "Made inactive (N)" list under the summary (account, name, new B/F, status / "Reactivated dd MMM yyyy HH:mm by X" in EAT) with a Reactivate button per InActive row (`customers.write`), confirm "Reactivate NAME? They become Active and their missed year rows and bills are added.", then reload the list.
- [ ] **Step 3:** Customers list: InActive rows get a Reactivate row-action (`customers.write`), same confirm, then reload; result notice "NAME is active again. Added: 2031." (or "No year rows were needed.").
- [ ] **Step 4: Verify** `cd frontend && npx tsc -p tsconfig.app.json --noEmit` clean, dev build clean, browser check with stubbed API (checkbox and counts, run dialog list, Reactivate button on an InActive row; page does not scroll).
- [ ] **Step 5: Commit** `feat(billing): exclude box, made-inactive list and reactivate buttons`.

### Task 4: Record

- [ ] PROGRESS.md top entry (M32), full backend suite green, drop leftovers, commit `docs: year exclude and reactivate`.
