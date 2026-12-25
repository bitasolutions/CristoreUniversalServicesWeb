# Profit & Loss Report Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A read-only Profit & Loss report (income received, expenses by type, profit) for a date range, with Print and Excel. The Income screen also counts payment corrections.

**Architecture:**
- One aggregate query endpoint over `dbo.money_movement` (income) and `dbo.monthly_expense` (expenses), in a new `SqlMoneyStore` method.
- The income source list is shared with `Income` through one SQL fragment, so the two cannot disagree.
- One Angular screen using the existing PDF and Excel report helpers.

**Tech Stack:** .NET 10 minimal API, Dapper, SQL Server 2014; Angular 22, Tailwind 4.

**Spec:** `docs/superpowers/specs/2026-12-25-profit-loss-design.md`

## Global Constraints

- No migration.
- Income kinds: `CustomerPayment`, `CustomerPaymentEdit` (regular); `InvoicePayment`, `Reversal` (invoice).
- Copy:
  - "Choose a from date on or before the to date."
  - "Choose at most one year."
  - "Payment correction"
  - "No type"
  - "Loss"
- Access: `accounts.read` AND `expenses.read` (Admin always) through a new policy `profit-loss`.
- UI: no page/document scroll; dates in EAT (`businessDate()`).

## Review Focus

1. A downward correction (−200) lowers both the P&L and the Income total equally. Test `CorrectionsCountInIncomeAndPnl` (Task 1).
2. P&L total income equals the Income screen total for the same dates. Test `PnlIncomeMatchesIncomeScreen` (Task 2).
3. Expenses with no type, and pay-later bills, are counted. Test `PnlExpensesByTypeIncludeBillsAndUntyped` (Task 2).
4. A user with only one of the two permissions gets 403. Test `PnlNeedsBothPermissions` (Task 2).
5. A loss (expenses > income) gives a negative profit, not 0 (the desktop bug). Asserted in `PnlExpensesByTypeIncludeBillsAndUntyped` (Task 2).

---

### Task 1: Income counts payment corrections

**Files:** Modify `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlMoneyStore.cs` (`IncomeFrom`, Source CASE); Test `tests/CristoreServicesManagement.Tests/ProfitLossTests.cs`.

**Interfaces — Produces:** `internal const string IncomeKinds = "'CustomerPayment','CustomerPaymentEdit','InvoicePayment','Reversal'"` in `SqlMoneyStore`, used by `IncomeFrom` and Task 2.

- [ ] **Step 1: Write the failing test `CorrectionsCountInIncomeAndPnl`** (Income part only for now).
  - Insert money movements directly for date 2001-03-10 on the Cash account: `CustomerPayment` +1000, `CustomerPaymentEdit` −200.
  - GET `/api/money/income?from=2001-03-01&to=2001-03-31&take=100` gives `TotalAmount == 800`.
  - One item has Source "Payment correction" and Amount −200.
  - `&source=regular` also totals 800.
- [ ] **Step 2: Run it.** `t.sh "FullyQualifiedName~ProfitLossTests"` → FAIL (TotalAmount 1000).
- [ ] **Step 3: Implement** in `IncomeFrom`: `m.sourcekind IN (` + IncomeKinds + `)`. The regular filter becomes `m.sourcekind IN ('CustomerPayment','CustomerPaymentEdit')`. Source CASE: `CustomerPayment` → 'Regular payment', `CustomerPaymentEdit` → 'Payment correction', else 'Invoice payment'.
- [ ] **Step 4: Run** `t.sh "FullyQualifiedName~ProfitLossTests|FullyQualifiedName~MoneyAccountTests|FullyQualifiedName~BillingMonthTests"` → PASS.
- [ ] **Step 5: Commit** `fix(income): count payment corrections as income`.

### Task 2: P&L endpoint

**Files:** Modify `src/CristoreServicesManagement.Contracts/Models.cs`, `src/CristoreServicesManagement.Application/IApplicationStore.cs` (the interface that has `Income`), `SqlMoneyStore.cs`, `src/CristoreServicesManagement.Api/Program.cs`; Test `ProfitLossTests.cs`.

**Interfaces — Produces:**
```csharp
public sealed record ProfitLossLine(string Label, decimal Amount);
public sealed record ProfitLossReport(DateTime From, DateTime To, IReadOnlyList<ProfitLossLine> Income, decimal TotalIncome,
    IReadOnlyList<ProfitLossLine> Expenses, decimal TotalExpenses, decimal Profit);
Task<ProfitLossReport> ProfitLoss(DateTime from, DateTime to, CancellationToken ct);  // same interface as Income
```
- `GET /api/reports/profit-loss?from=&to=`: the defaults are the first of this month and today (EAT). Policy `profit-loss` = authenticated and (admin role, or both permissions).
- Income lines, always both, in this order: "Regular payments" (CustomerPayment + CustomerPaymentEdit) and "Invoice payments" (InvoicePayment + Reversal).
- Expense lines: `SUM(e.amount)` grouped by `ISNULL(t.expenses_category,'No type')`, ordered by label. Every row of `monthly_expense` with `[date]` in range, whatever `onaccount` is.

- [ ] **Step 1: Write the failing tests.**
  - `PnlIncomeMatchesIncomeScreen`: seed movements in 2001-04 (CustomerPayment 1000, CustomerPaymentEdit 50, InvoicePayment 600, Reversal −100, ExpensePaidNow −300).
    - Report Income = [("Regular payments", 1050), ("Invoice payments", 500)] and TotalIncome 1550.
    - TotalIncome equals the Income screen's `TotalAmount` for the same dates.
  - `PnlExpensesByTypeIncludeBillsAndUntyped`: in 2001-05, seed expenses directly:
    - type FUEL 400 paid now; type FUEL 100 with onaccount=1; no type (expenseid not matching any category) 50;
    - income: CustomerPayment 300.
    - Expect Expenses = [("FUEL" type name, 500), ("No type", 50)] (ordered), TotalExpenses 550, Profit −250.
  - `PnlValidates`: from after to gives 400 with the first copy; 2001-01-01..2002-06-01 gives 400 "Choose at most one year.".
  - `PnlNeedsBothPermissions`: `M12.SignIn(databases, "accounts.read")` gives 403; `"accounts.read","expenses.read"` gives 200; Admin gives 200.
  - Also complete `CorrectionsCountInIncomeAndPnl`: the P&L for 2001-03 has TotalIncome 800.
- [ ] **Step 2: Run them** → FAIL (404).
- [ ] **Step 3: Implement.** Two queries in one connection. Validation throws ArgumentException with the copy (400 via the existing middleware).
- [ ] **Step 4: Run** `t.sh "FullyQualifiedName~ProfitLossTests"` → PASS.
- [ ] **Step 5: Commit** `feat(reports): profit and loss endpoint`.

### Task 3: P&L screen, Print, Excel and handoff

**Files:**
- Create:
  - `frontend/src/app/features/money/profit-loss.component.ts`
  - `frontend/src/app/features/money/profit-loss-report.ts` (PDF `PdfTableReport` and Excel `StatementWorkbook` builders)
  - `docs/modules/M27-profit-loss-handoff.md`
- Modify:
  - `frontend/src/app/api.ts` (types)
  - `frontend/src/app/features/money/money.service.ts`, or the service the Income screen uses (`profitLoss(from, to)`)
  - `app.routes.ts`: `accounts/profit-loss`, guards `[sessionGuard, permissionGuard('accounts.read'), permissionGuard('expenses.read')]`, title "Profit & Loss · Cristore Services Management"
  - `app.ts`: Accounts › "Profit & Loss" with `allGrants: ['accounts.read','expenses.read']`
  - `home.component.ts`: Reports card "Profit & Loss", grants both, `all: true`
  - `PROGRESS.md`

- [ ] **Step 1: Build the screen.**
  - From/To inputs, Refresh, Print, Excel.
  - Income section, Expenses section, the Profit line ("Loss" in red when negative).
  - The panel scrolls inside; the page does not.
- [ ] **Step 2: Build the Print/Excel builders** with `reportSheet` and the Who owes PDF pattern: company header and "From – To" scope.
- [ ] **Step 3: Verify.** `npx tsc -p tsconfig.app.json --noEmit` and `npx ng build --configuration development` → no errors. Headless QA with a stubbed API: the figures render, the loss shows red, the Print dialog opens, no document scroll, no console errors. Look at the screenshot.
- [ ] **Step 4: Write the M27 handoff** (manual checklist, test counts) and update PROGRESS. Run the full suite `t.sh ""` → all pass, leftover dropped.
- [ ] **Step 5: Commit** `feat(reports): profit and loss screen and M27 handoff`.
