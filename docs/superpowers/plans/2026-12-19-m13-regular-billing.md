# M13 Regular-customer Billing and Payments Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Generate a billing year for regular (Cash) customers from a preview, record their payments exactly as the desktop
does and as income in the money accounts, with a complete before/after audit and reversal instead of editing.

**Architecture:** One additive tenant migration (014) adds run, payment, reversal and effect tables and widens two CHECKs.
A `SqlBillingStore` owns generation (preview, confirm, runs); a single internal writer `RegularPaymentPoster` owns every
write that a regular payment or its reversal makes to `dbo.balance`, `dbo.paidtoday`, `dbo.customer_statement` and
`dbo.money_movement` (via `MoneyLedger`), and records each change as an effect row. The frontend adds a Billing page
(Generate, Runs, Payments) under Customers and an Income screen under Accounts.

**Tech Stack:** ASP.NET Core .NET 10 minimal API, Dapper, SQL Server 2014; Angular 22 standalone + signals + reactive forms + Tailwind.

**Spec:** `docs/superpowers/specs/2026-12-19-m13-regular-billing-design.md`

## Global Constraints

- Migration `database/universal/014_regular_billing.sql`: new, numbered, additive, replay-safe (`IF OBJECT_ID ... IS NULL`, CHECK
  widened only when `definition NOT LIKE '%billing.reverse%'` / `'%CustomerPayment%'`). Never drop or edit applied scripts. No DELETE grant.
  Billing tables are created only when `dbo.balance`, `dbo.paidtoday`, `dbo.customer_statement` and `dbo.customer` exist (bare web-only databases skip them, as 013 does).
- Regular customer = `dbo.customer` with `status='Active'`, `category='Cash'`, `ISNULL(paymentperiod,1)=1`.
- Desktop-identical writes (InvoicingService.cs `MonthlyBilling`/`SaveToStatement`, read-only reference):
  - `balance`: `code=''`, 12 month columns 0, `[year]`, `estateid`=customer.estateid, `charges`=customer.charges, `bf`=`openingbalance`=`cbalance`=new bf, `StartingMonth`.
  - Bill line: `customer_statement(invoice_no='{Mmm}/{yyyy}', cust_acc, date=today, amount=charges, paid=0, memo='{Mmm}/{yyyy}', entrydate=today,
    statementcomment='Invoice/Bill', billyear=yyyy)`; `Mmm` = invariant-culture `MMM` (`Jan` … `Dec`).
  - Payment: `paidtoday(date, amount, payment_id=<receipt number>, username, entrydate=today, paidmode, customer=account, paidmonth='{monthname lower}/{yyyy}'
    e.g. `august/2026`, transactionno=<reference or receipt number>)`; `paidmode` spelled as the desktop does: `CASH`, `Mpesa`, `Bank`.
  - Payment statement line: `invoice_no=paidmonth, cust_acc, date=payment date, amount=0, paid=amount, memo=transactionno (max 55), entrydate=today,
    statementcomment='Payment', billyear=payment year`.
- `balance` month columns are `decimal(15,0)`: regular payment amounts must be **whole shillings** > 0 (cents → 400 "Enter the amount in whole shillings.").
- New bf for a customer with a previous-year row: `(13 − prev.StartingMonth) × prev.charges + prev.bf − prev.received` (= 12 × charges for StartingMonth 1, as the spec states);
  negative kept (credit). No previous-year row: bf 0, StartingMonth = month of `account_date` when it falls in the billed year, else 1.
- Default year: next year in December, else the current year (Africa/Nairobi date).
- One exclusive transaction-scoped application lock `cristore-billing` (`sp_getapplock`, `@LockOwner='Transaction'`, timeout 30 s) is taken by generation,
  payment and reversal, so a payment cannot slip between a year being closed and its bf being written.
- Payment modes `Cash`, `M-Pesa`, `Bank transfer` via `MoneyRules`; accounts via `MoneyLedger.AccountFor`; income movement sourcekind `CustomerPayment`
  (+amount on payment, −amount on reversal, same sourceid = payment id).
- Receipt numbers come from the existing `document_counter` row `Receipt` (`RCT-000001`), one series with M12 receipts.
- Permissions `billing.read`, `billing.generate`, `billing.payments`, `billing.reverse`; built-in `user` role gets all four (M07 rule: everything except `users.manage`).
- Commit locally only, never push; trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- UI rules: modal forms, no outside-click dismissal, no page scroll, 15-row pager, `[formGroup]` on every form, number inputs without spinners and left aligned,
  date-range filters default one month ago → today with future dates disabled.
- Test command (API may be running): `dotnet test tests/CristoreServicesManagement.Tests --artifacts-path C:\Users\devcom\AppData\Local\Temp\claude\s\018375763546\scratchpad\testbuild`
  with `CRISTORE_INTERNAL_SQL_ADMIN` and `CRISTORE_INTERNAL_SOURCE_ROOT=d:\project\ServicesProjects\sqlserver\UniversalServicesV3`. After the run, 0 `CristoreServicesManagement_Internal_*` databases remain.
  Frontend check: `npx ng build --configuration development` in `frontend/`.
- KijaniWaste and universal: read-only queries only.

## Review Focus

1. **Two generations at once, or a crash half-way, then a re-run** — no duplicate `balance` rows or bill lines; the second run fills only gaps.
   Test in Task 3 (`ConcurrentRunsCreateEachRowAndBillOnce`, `RerunFillsOnlyMissingBills`).
2. **Payment dated in a year that has no balance row for the customer** (e.g. 2 January before generation) — 400 "Generate {year} billing first.", nothing written. Test in Task 4.
3. **Payment into a closed year** — every later year's bf/openingbalance/cbalance drops by the amount, each change is an effect row, and reversal restores all of them. Test in Tasks 4 and 5.
4. **Customer made inactive or moved to Credit after billing** — payments against an existing balance row still post; the customer is not billed in the next run. Test in Task 4.
5. **Same M-Pesa code entered twice** (in `paidtoday` from the desktop or in a non-reversed web payment) — 400; allowed again after the web payment is reversed. Test in Task 4.

---

## File Structure

Backend
- `database/universal/014_regular_billing.sql` — permissions, sourcekind CHECK, billing tables, grants.
- `src/CristoreServicesManagement.Domain/BillingRules.cs` — pure rules (labels, bf, starting month, flags, default year, amounts).
- `src/CristoreServicesManagement.Contracts/Models.cs` — new records (below).
- `src/CristoreServicesManagement.Application/IApplicationStore.cs` — `Permissions.All`, `IBillingStore`, `IMoneyStore.Income`.
- `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlBillingStore.cs` (preview, generate, runs), `SqlBillingStore.Payments.cs` (list/read/receive/reverse),
  `RegularPaymentPoster.cs` (the only writer for regular payments), `BillingLock.cs`; `SqlMoneyStore.cs` (income).
- `src/CristoreServicesManagement.Api/Program.cs` — DI + endpoints.
- Tests: `BillingTests.cs`, `RegularPaymentTests.cs` (new); `RulesTests.cs`, `MoneyAccountTests.cs`, `IsolatedTenantDatabases.cs` modified.

Frontend (`frontend/src/app/`)
- `features/billing/billing.service.ts`, `billing-page.component.ts`, `generate-tab.component.ts`, `runs-tab.component.ts`, `run-dialog.component.ts`,
  `regular-payments-tab.component.ts`, `receive-regular-payment-dialog.component.ts`, `regular-payment-dialog.component.ts`.
- `features/money/income.component.ts`; `money.service.ts` modified.
- Modified: `app.ts`, `app.routes.ts`, `features/access/access.service.ts`, `features/home/home.component.ts`.
- Docs: `docs/modules/M13-regular-billing-handoff.md`, `PROGRESS.md`.

---

### Task 1: Migration 014, permissions and test fixture

**Files:**
- Create: `database/universal/014_regular_billing.sql`
- Modify: `src/CristoreServicesManagement.Application/IApplicationStore.cs:7`, `frontend/src/app/features/access/access.service.ts`,
  `tests/CristoreServicesManagement.Tests/IsolatedTenantDatabases.cs` (add `DesktopPaymentTables` = the `dbo.paidtoday` definition from `evidence/legacy/schema.sql:835`,
  created after `DesktopCustomerTables`; run 014 after 013)
- Test: `tests/CristoreServicesManagement.Tests/BillingTests.cs`

**Interfaces:**
- Tables (`dbo`, `id int IDENTITY PK` unless stated):
  - `billing_run(id, [year] int, username varchar(45), recordedutc datetime2(0), customers int, rowscreated int, billlines int, totalbf decimal(15,2))`.
  - `billing_run_line(id, runid FK billing_run, account varchar(45), balanceid int NOT NULL, rowcreated bit, billlines int, startingmonth int,
    previousyearfound bit, previouscharges decimal(10,2) NULL, previousbf decimal(10,2) NULL, previousreceived decimal(15,2) NULL, newbf decimal(10,2), flags varchar(80))`; index `(runid, id)`.
  - `regular_payment(id, number varchar(12) unique, account varchar(45), [date] date, [year] int, amount decimal(15,2) CHECK > 0, mode varchar(15) CHECK IN ('Cash','M-Pesa','Bank transfer'),
    accountid FK money_account, reference varchar(50) NULL, notes varchar(255) NULL, username varchar(45), recordedutc datetime2(0))`; indexes `(account, [date])`, `(reference)`.
  - `regular_payment_reversal(paymentid int PK FK regular_payment, reason varchar(150) NOT NULL, username varchar(45), recordedutc datetime2(0))`.
  - `regular_payment_effect(id, paymentid FK, reversal bit, tablename varchar(30), rowid int, columnname varchar(30), before decimal(15,2) NULL, after decimal(15,2) NULL)`;
    index `(paymentid, id)`. An inserted row is one effect with `columnname='(new row)'`, `before NULL`, `after = amount`.
- `CK_money_movement_sourcekind` re-created with the previous four values plus `'CustomerPayment'`.
- Both permission CHECKs re-created with all 013 values plus the four billing codes; `user` role gets the four.
- Grants to `app_runtime`: SELECT, INSERT on the five new tables; SELECT, INSERT on `dbo.paidtoday` and `dbo.customer_statement`; SELECT, INSERT, UPDATE on `dbo.balance`
  (keep any grant already present).
- `Permissions.All` gains the four codes. Access labels: module `Billing` — `billing.read` "View billing, runs and payments", `billing.generate` "Generate a billing year",
  `billing.payments` "Receive regular-customer payments", `billing.reverse` "Reverse regular-customer payments".

- [ ] **Step 1: Write the failing test** `MigrationAddsBillingTablesPermissionsAndReplays`: both tenants have the five tables; inserting a `money_movement` with
  sourcekind `CustomerPayment` succeeds (and `Bogus` fails, 547); `user` role has the four codes; replaying 014 changes nothing (permission count, table list).
- [ ] **Step 2: Run** — FAIL (`Invalid object name 'dbo.billing_run'`).
- [ ] **Step 3: Write 014** in 013's shape (throw unless `dbo.money_movement` exists; header comment records the owner decisions of 19 December 2026 and the five
  "calls" from the spec); add the fixture table and script line; update `Permissions.All` and labels.
- [ ] **Step 4: Run** the whole suite — PASS, 0 test databases left.
- [ ] **Step 5: Commit** `feat(M13): migration 014 for regular billing and payments`.

### Task 2: Billing rules

**Files:**
- Create: `src/CristoreServicesManagement.Domain/BillingRules.cs`
- Test: `tests/CristoreServicesManagement.Tests/RulesTests.cs`

**Interfaces:**
- `BillingRules.BillLabel(int year, int month) : string` → `"Jan/2027"`.
- `BillingRules.PaidMonth(DateTime date) : string` → `"august/2026"`.
- `BillingRules.MonthColumn(int month) : string` → `"january"` … `"december"` (the only source of column names put into SQL text; whitelist).
- `BillingRules.NewBf(int prevStartingMonth, decimal prevCharges, decimal prevBf, decimal prevReceived) : decimal`.
- `BillingRules.StartingMonth(int year, DateTime accountDate) : int`.
- `BillingRules.Flags(bool previousYearFound, decimal newBf, decimal prevReceived, bool rowExists) : string[]` — any of `"Credit carried"` (newBf < 0),
  `"Paid nothing"` (previous year found and received 0), `"New customer"` (no previous year), `"Missing bills"` (row exists).
- `BillingRules.DefaultYear(DateTime today) : int`.
- `BillingRules.Amount(decimal amount) : decimal` — > 0 and whole, else `ArgumentException("Enter the amount in whole shillings.")`.
- `BillingRules.DesktopPaidMode(string mode) : string` — `Cash`→`CASH`, `M-Pesa`→`Mpesa`, `Bank transfer`→`Bank`.

- [ ] **Step 1: Failing test** `BillingRulesMatchTheDesktop`: `BillLabel(2027,1)=="Jan/2027"`, `BillLabel(2027,12)=="Dec/2027"`; `PaidMonth(2026-08-29)=="august/2026"`;
  `MonthColumn(9)=="september"`, `MonthColumn(13)` throws; `NewBf(1,500,200,5000)==1200`; `NewBf(1,500,0,7000)==-1000` (credit kept); `NewBf(4,500,0,0)==4500`;
  `StartingMonth(2027, 2027-04-10)==4`, `StartingMonth(2027, 2025-04-10)==1`; `Flags(false,0,0,false)` = `["New customer"]`; `Flags(true,-50,700,false)` = `["Credit carried"]`;
  `Flags(true,6000,0,false)` = `["Paid nothing"]`; `DefaultYear(2026-12-19)==2027`, `DefaultYear(2026-11-30)==2026`; `Amount(500.5m)` and `Amount(0)` throw;
  `DesktopPaidMode("M-Pesa")=="Mpesa"`.
- [ ] **Step 2: Run** — FAIL (type missing).
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** `feat(M13): billing rules`.

### Task 3: Preview, generate and runs (store + API)

**Files:**
- Create: `Infrastructure.SqlServer/SqlBillingStore.cs`, `Infrastructure.SqlServer/BillingLock.cs`
- Modify: `Contracts/Models.cs`, `Application/IApplicationStore.cs`, `Api/Program.cs`
- Test: `tests/CristoreServicesManagement.Tests/BillingTests.cs`

**Interfaces:**
- Contracts:
  - `BillingPreviewLine(string Account, string Name, string? EstateName, string HouseNo, decimal Charges, int StartingMonth, decimal? PreviousBf, decimal? PreviousReceived, decimal NewBf, int BillLines, string[] Flags)`
  - `BillingPreview(int Year, IReadOnlyList<BillingPreviewLine> Items, int Total, int Customers, int BillLines, decimal TotalBf, IReadOnlyDictionary<string,int> FlagCounts)` — totals cover the whole filter, `Items` the page.
  - `BillingRunInput(int Year)`
  - `BillingRunView(int Id, int Year, string Username, DateTime RecordedUtc, int Customers, int RowsCreated, int BillLines, decimal TotalBf)`
  - `BillingRunLineView(string Account, string Name, int BalanceId, bool RowCreated, int BillLines, int StartingMonth, decimal? PreviousCharges, decimal? PreviousBf, decimal? PreviousReceived, decimal NewBf, string Flags)`
  - `BillingRunPage(BillingRunView Run, IReadOnlyList<BillingRunLineView> Items, int Total)`
- `IBillingStore` (this task): `Preview(int year, int? estateId, string? flag, int skip, int take, CancellationToken)`, `Generate(BillingRunInput, Actor, CancellationToken) : Task<BillingRunView>`,
  `Runs(int skip, int take, CancellationToken) : Task<(IReadOnlyList<BillingRunView> Items, int Total)>` (newest first), `Run(int id, string? search, int skip, int take, CancellationToken) : Task<BillingRunPage?>`.
- `BillingLock.Take(SqlConnection c, DbTransaction tx, CancellationToken ct) : Task` — `sp_getapplock 'cristore-billing'`, throws `ConcurrencyConflictException("Billing is busy; try again.")` when the result < 0.
- One SQL computation (a private method used by both Preview and Generate) returns the candidate lines: regular customers with no row for the year, plus any customer
  (regular or not) whose row for the year lacks bill labels from its `StartingMonth` to 12 (`statementcomment='Invoice/Bill' AND billyear=@year AND invoice_no=label`).
- Generate: year must be between current year − 1 and current year + 1 (else 400); open tx, take lock, recompute, for each line insert the row (if missing,
  `UPDLOCK, HOLDLOCK` existence check on `account+year`) and only the missing bill lines; insert run and run lines; audit `BillingGenerated` (year, counts).
  Zero candidates → 400 "Nothing to generate for {year}." (no run recorded).
- Endpoints: `GET /api/billing/preview?year&estateId&flag&skip&take` (`billing.read`), `POST /api/billing/runs` (`billing.generate`, 201),
  `GET /api/billing/runs?skip&take`, `GET /api/billing/runs/{id}?search&skip&take` (`billing.read`).

- [ ] **Step 1: Failing tests** (seed customers/rows with SQL helpers in the test class):
  - `PreviewComputesNewBfAndFlags` — A: 2026 row charges 500, bf 200, received 5000 → NewBf 1200; B: received 7000, bf 0 → −1000 "Credit carried"; C: received 0, bf 0 → 6000 "Paid nothing";
    D: created 2027-03-05, no 2026 row, previewing 2027 → StartingMonth 3, BillLines 10, "New customer"; inactive, Credit-category and paymentperiod 3 customers absent; nothing written.
  - `GenerateWritesDesktopRowsBillsAndRun` — after POST: `balance` row for A has `bf=openingbalance=cbalance=1200`, `code=''`, months 0, `StartingMonth 1`, charges = customer charges,
    estateid; 12 bill lines with `invoice_no 'Jan/2027'…'Dec/2027'`, `memo = invoice_no`, `statementcomment 'Invoice/Bill'`, `billyear 2027`; run lines carry the inputs; audit row exists.
  - `RerunFillsOnlyMissingBills` — delete two of A's bill lines and add a new customer by SQL; second POST creates 1 row and 2 + 12 lines; third POST → 400 "Nothing to generate".
  - `ConcurrentRunsCreateEachRowAndBillOnce` — two parallel POSTs → one 201 and one 400/409; no duplicate rows or labels.
  - `GenerateNeedsBillingGenerate` — `billing.read` only → 403 on POST, 200 on preview; tenant B run id → 404 in tenant A.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** whole suite — PASS.
- [ ] **Step 5: Commit** `feat(M13): billing preview, generation and run log`.

### Task 4: Regular payment writer and receiving payments (store + API)

**Files:**
- Create: `Infrastructure.SqlServer/RegularPaymentPoster.cs`, `Infrastructure.SqlServer/SqlBillingStore.Payments.cs`
- Modify: `Contracts/Models.cs`, `Application/IApplicationStore.cs`, `Api/Program.cs`
- Test: `tests/CristoreServicesManagement.Tests/RegularPaymentTests.cs`

**Interfaces:**
- `internal static class RegularPaymentPoster`:
  - `Task<int> Post(SqlConnection c, DbTransaction tx, RegularPaymentInput input, string mode, (int Id, string Name) account, string number, Actor actor, DateTime today, DateTime nowUtc, CancellationToken ct)`
    — caller has validated and taken the lock. Writes: `regular_payment`; `paidtoday`; statement `Payment` line; `balance.{MonthColumn} += amount` on the payment-year row;
    for each later-year row of the account (ascending) `bf`, `openingbalance`, `cbalance` −= amount; `MoneyLedger.Record(+amount, "CustomerPayment", paymentId, "Payment {RCT} from {account} {name}")`.
    Every insert and every changed column → one `regular_payment_effect` (`reversal=0`) with before/after read under `UPDLOCK` in the same statement (`OUTPUT deleted.x, inserted.x`).
  - `Task Reverse(SqlConnection c, DbTransaction tx, int paymentId, string reason, Actor actor, DateTime today, DateTime nowUtc, CancellationToken ct)` — reads the payment's
    `reversal=0` effects and writes the opposite: `paidtoday` row with −amount (same paidmonth, `payment_id` = number, transactionno = `REV {number}`), statement `Payment` line with
    `paid = −amount`, memo `REV {number}`; month column −amount on the same row; later-year bf columns +amount; `MoneyLedger.Record(−amount, "CustomerPayment", paymentId, "Reversed {RCT}: {reason}")`;
    `regular_payment_reversal` row; effects with `reversal=1`.
- The poster is the only code that writes `paidtoday`, `Payment` statement lines or month columns. Column names come only from `BillingRules.MonthColumn`.

- Contracts:
  - `RegularCustomerView(string Account, string Name, string? Contact, string? EstateName, string HouseNo, string Status, decimal Charges, int? Year, decimal? Balance)` —
    Balance = months elapsed (12 for a closed year, else current month; from StartingMonth) × charges + bf − received, for the latest row.
  - `RegularPaymentInput(string? Account, DateTime Date, decimal Amount, string? Mode, int? AccountId, string? Reference, string? Notes)`
  - `PaymentEffectView(bool Reversal, string Table, int RowId, string Column, decimal? Before, decimal? After)`
  - `RegularPaymentView(int Id, string Number, string Account, string Name, DateTime Date, int Year, decimal Amount, string Mode, string AccountName, string? Reference, string? Notes,
    string Username, DateTime RecordedUtc, bool Reversed, string? ReverseReason, string? ReversedBy, IReadOnlyList<PaymentEffectView> Effects)` — list rows carry empty `Effects`.
  - `RegularPaymentPage(IReadOnlyList<RegularPaymentView> Items, int Total, decimal TotalAmount)` — TotalAmount excludes reversed.
  - `RegularPaymentReverseInput(string? Reason)`
- `IBillingStore` adds: `Customers(string? search, CancellationToken)` (max 20; account, name, contact, house; any status, with a balance row),
  `Payments(string? search, DateTime? from, DateTime? to, int skip, int take, CancellationToken)`, `Payment(int id, CancellationToken)`,
  `ReceivePayment(RegularPaymentInput, Actor, CancellationToken) : Task<RegularPaymentView>`, `ReversePayment(int id, RegularPaymentReverseInput, Actor, CancellationToken)`.
- Receive validation (400): unknown account; date in the future; `BillingRules.Amount`; `MoneyRules.Mode`/`Reference`; no balance row for the payment year →
  "Generate {year} billing first."; reference already in `paidtoday.transactionno` or in a non-reversed `regular_payment.reference` → "This transaction number is already recorded.".
  Then tx → `BillingLock.Take` → `MoneyLedger.AccountFor` → take `RCT` number (as M12) → `RegularPaymentPoster.Post` → audit `RegularPaymentReceived`.
- Endpoints: `GET /api/billing/customers?search`, `GET /api/billing/payments?search&from&to&skip&take`, `GET /api/billing/payments/{id}` (`billing.read`);
  `POST /api/billing/payments` (`billing.payments`, 201).

- [ ] **Step 1: Failing tests:**
  - `PaymentWritesDesktopRowsAndIncome` — 2026 row; pay 1500 M-Pesa ref `uht9r4lnkh` dated 2026-08-29 → `paidtoday(amount 1500, paidmode 'Mpesa', paidmonth 'august/2026',
    transactionno 'UHT9R4LNKH', customer = account, payment_id = number)`; statement line `Payment`, `paid 1500`, `invoice_no 'august/2026'`, `billyear 2026`; `august` 0 → 1500;
    Mobile money balance +1500 with movement `CustomerPayment`; effects list paidtoday (new row), customer_statement (new row), balance.august 0→1500, money_movement (new row).
  - `SecondPaymentSameMonthAdds` — 1500 then 500 Cash in August → `august = 2000`, Petty cash +500, `paidmode 'CASH'`.
  - `PaymentIntoClosedYearAdjustsEveryLaterYear` — rows 2025, 2026, 2027 for one account; pay 300 dated 2025-12-30 → `december` of 2025 +300; 2026 and 2027 bf/openingbalance/cbalance each −300; six effect rows for them.
  - `PaymentsAreRefusedWithoutWriting` — no row for the year → 400 "Generate 2027 billing first."; 500.50 → 400; future date → 400; Cheque → 400; duplicate M-Pesa code
    (already in `paidtoday` via SQL) → 400; after each, `paidtoday`, statement and movement counts are unchanged.
  - `InactiveOrCreditCustomerWithARowCanStillPay` — set status `Inactive` (and separately category `Credit`) after generating → 201.
  - `PaymentsNeedBillingPayments` — `billing.read` only → 403 on POST, 200 on GET; tenant B payment id → 404 in tenant A.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement** the poster and the store methods.
- [ ] **Step 4: Run** whole suite — PASS.
- [ ] **Step 5: Commit** `feat(M13): receive regular-customer payments through one audited writer`.

### Task 5: Reversal

**Files:**
- Modify: `SqlBillingStore.Payments.cs`, `Api/Program.cs`
- Test: `tests/CristoreServicesManagement.Tests/RegularPaymentTests.cs`

**Interfaces:**
- `POST /api/billing/payments/{id}/reverse` (`billing.reverse`) → `RegularPaymentView`. Reason required (max 150) → 400; already reversed → 400 "This payment is already reversed.".
  Tx → lock → `RegularPaymentPoster.Reverse` → audit `RegularPaymentReversed`.

- [ ] **Step 1: Failing tests:**
  - `ReversalRestoresEveryTouchedValue` — closed-year payment from Task 4 reversed → 2025 `december`, 2026/2027 bf columns back to their before values; Mobile money balance back;
    negative `paidtoday` and statement lines exist (net 0 for the account); view shows `Reversed`, reason and `reversal=1` effects; no row was deleted or updated except balance columns.
  - `ReversalRules` — no reason → 400; twice → 400; `billing.payments` without `billing.reverse` → 403; after reversal the same M-Pesa code can be received again → 201.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** whole suite — PASS.
- [ ] **Step 5: Commit** `feat(M13): reverse regular payments with reason`.

### Task 6: Income view (API)

**Files:**
- Modify: `Contracts/Models.cs`, `Application/IApplicationStore.cs` (`IMoneyStore.Income`), `Infrastructure.SqlServer/SqlMoneyStore.cs`, `Api/Program.cs`
- Test: `tests/CristoreServicesManagement.Tests/MoneyAccountTests.cs`

**Interfaces:**
- `IncomeLineView(int Id, DateTime Date, string AccountName, string Source, int SourceId, string Description, decimal Amount, string Username)` — Source `Regular payment` | `Invoice payment`.
- `IncomePage(IReadOnlyList<IncomeLineView> Items, int Total, decimal TotalAmount, IReadOnlyList<(string AccountName, decimal Amount)> ByAccount)`.
- `IMoneyStore.Income(DateTime from, DateTime to, int? accountId, string? source, int skip, int take, CancellationToken)`. Income = movements with sourcekind `CustomerPayment` or
  `InvoicePayment`, plus `Reversal` movements whose sourceid is a `customer_receipt` (first confirm with grep that only receipt reversal writes `Reversal`; ledger a ruling if not). Newest first.
- `GET /api/money/income?from&to&accountId&source&skip&take` (`accounts.read`).

- [ ] **Step 1: Failing test** `IncomeListsRegularAndInvoicePaymentsNetOfReversals` — a regular payment 1000 Cash, an invoice receipt 600 M-Pesa, a reversed regular payment 200,
  an expense payment 300 → TotalAmount 1600; ByAccount Petty cash 1000, Mobile money 600; the expense is absent; filter `source=regular` → 1000.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** whole suite — PASS.
- [ ] **Step 5: Commit** `feat(M13): income view over money accounts`.

### Task 7: Billing screens

**Files:**
- Create: the `features/billing/*` files listed above
- Modify: `app.ts` (Customers ▾ gains `{ label: 'Billing', route: '/customers/billing', grant: 'billing.read' }` after Customers), `app.routes.ts`
  (`/customers/billing` with `permissionGuard`), `features/home/home.component.ts` (Billing card)

**Interfaces:**
- `BillingService` mirrors Tasks 3, 4, 5 in camelCase: `preview(year, filter, skip, take)`, `generate(year)`, `runs(skip, take)`, `run(id, search, skip, take)`, `customers(search)`,
  `payments(filter, skip, take)`, `payment(id)`, `receive(input)`, `reverse(id, reason)`.
- Billing page tabs: **Generate**, **Runs**, **Payments**.
  - Generate: year select (default `BillingRules.DefaultYear` equivalent from the API preview's `Year` when none given), estate and flag filters, totals strip (customers, bill lines,
    total bf, one count chip per flag), table (Account, Name, Estate/House, Charges, Prev. bf, Prev. received, New bf — red when negative, From month, Bills, Flags), pager;
    **Generate {year}** button (`billing.generate`) opens a confirm modal repeating the totals; on success show the run dialog.
  - Runs: table (Year, When, By, Customers, Rows, Bill lines, Total bf), pager; row → run dialog (lines with inputs and flags, search, pager).
  - Payments: search + date range, total strip, table (No., Date, Account, Name, Amount, Mode, Account, Reference, Reversed badge), pager, **Receive payment** (`billing.payments`).
- Receive dialog: customer search-select (`customers(search)`, shows balance and status), date (no future), amount (whole shillings, no spinner), `PaymentModeFieldsComponent`
  (`direction: 'in'`), notes; after save open the payment dialog.
- Payment dialog: details; **What was updated** table from `Effects` (Table, Row, Column, Before → After; reversal rows marked); **Reverse** with reason (`billing.reverse`, not reversed).

- [ ] **Step 1:** Implement.
- [ ] **Step 2: Run** frontend build — succeeds.
- [ ] **Step 3: Commit** `feat(M13): billing, runs and regular payments screens`.

### Task 8: Income screen

**Files:**
- Create: `features/money/income.component.ts`
- Modify: `features/money/money.service.ts` (`income(filter, skip, take)`), `app.ts` (Accounts ▾ gains `Income` `/accounts/income` `accounts.read`), `app.routes.ts`

- [ ] **Step 1:** Implement: date range (UI rule default), account and source filters, totals strip with per-account amounts, table (Date, Account, Source, Description, Amount, By), pager.
- [ ] **Step 2: Run** frontend build — succeeds.
- [ ] **Step 3: Commit** `feat(M13): income screen`.

### Task 9: Handoff and full verification

**Files:**
- Create: `docs/modules/M13-regular-billing-handoff.md` (decisions incl. the five calls and every ledger ruling, tables, endpoints, permissions, tests run, owner checklist)
- Modify: `PROGRESS.md`

- [ ] **Step 1: Run** full backend suite — all pass (record the count); confirm 0 `CristoreServicesManagement_Internal_*` databases remain.
- [ ] **Step 2: Run** frontend build — succeeds.
- [ ] **Step 3:** Restart the Development API (durably allowed) with the SMS cipher variables from User scope; confirm in its log that 014 applied to the Development tenants.
  Do not apply 014 to KijaniWaste (not a registered Development tenant) — say so in the handoff.
- [ ] **Step 4:** Owner checklist: preview 2027 and read the flags; generate 2027; re-run and see "Nothing to generate"; receive a payment by each mode and open "What was updated";
  pay into 2026 after 2027 exists and see 2027 bf drop; reverse it; open Income; check the desktop still shows the same balance and statement for that customer.
- [ ] **Step 5: Commit** `docs(M13): handoff and progress`.
