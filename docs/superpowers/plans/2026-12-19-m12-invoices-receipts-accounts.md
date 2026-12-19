# M12 Invoices, Payments Received and Money Accounts Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Invoice credit customers with A4 PDF invoices, receive payments against those invoices into money accounts
(Petty cash, Mobile money, bank accounts), and make expense payments use the same accounts.

**Architecture:** One additive tenant migration (013) adds new `dbo` tables; desktop invoice tables and `dbo.accounts` are
not touched. Two new stores follow the M11 pattern (Dapper, `UPDLOCK, HOLDLOCK`, SHA256 version tokens, `app.AuditEvents`,
ArgumentException → 400, ConcurrencyConflictException → 409). Every money movement goes through one shared ledger helper.
The frontend ports the salon jsPDF renderer into `shared/pdf` and adds Invoices, Payments received, Receivables (rebuilt)
and Money accounts screens.

**Tech Stack:** ASP.NET Core .NET 10 minimal API, Dapper, SQL Server 2014; Angular 22 standalone + signals + reactive
forms + Tailwind; jsPDF 2.5.2 + jspdf-autotable 3.8.4.

**Spec:** `docs/superpowers/specs/2026-12-19-m12-invoices-receipts-accounts-design.md`

## Global Constraints

- Migration is a new numbered additive script `database/universal/013_invoices_receipts_accounts.sql`; replay-safe
  (`IF OBJECT_ID ... IS NULL`, `COL_LENGTH ... IS NULL`); never drop or edit applied scripts; no DELETE grant.
- Money columns `decimal(15,2)`; amounts with more than 2 decimals are rejected (400), as in M11.
- Payment modes are exactly `Cash`, `M-Pesa`, `Bank transfer`. Mode → account kind: `Cash` → `Cash`, `M-Pesa` → `MobileMoney`,
  `Bank transfer` → `Bank`.
- Seeded accounts: `Petty cash` (kind `Cash`) and `Mobile money` (kind `MobileMoney`), opening balance 0, opening date = migration date.
- Number formats `INV-000001`, `RCT-000001`, no gaps (counter row taken under `UPDLOCK` inside the saving transaction).
- New permissions: `invoices.read`, `invoices.write`, `payments.receive`, `accounts.read`, `accounts.write`; built-in `user` role gets all five.
- Credit customer = `dbo.customer.category` in (`Credit`, `Invoice`) and `status = 'Active'`.
- Default due date = invoice date + 30 days.
- Commit locally only, never push; trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- UI rules: modal forms, no outside-click dismissal, no page scroll, 15-row pager pattern, `[formGroup]` on every form
  (never bare `(ngSubmit)`), full-width textareas with the label on top.
- Test command: `dotnet test tests/CristoreServicesManagement.Tests --artifacts-path "$env:TEMP\cristore-artifacts"` with
  `CRISTORE_INTERNAL_SQL_ADMIN` and `CRISTORE_INTERNAL_SOURCE_ROOT` set. Frontend check: `npx ng build --configuration development` in `frontend/`.

## Review Focus

1. **Two users receiving against the same invoice at once** — second save must not overpay: re-read balances under
   `UPDLOCK, HOLDLOCK` inside the transaction. Test in Task 6 (`ConcurrentPaymentsCannotOverpayAnInvoice`).
2. **Cancelling an invoice that has just been paid** — refused once any non-reversed allocation exists. Test in Task 5.
3. **Bank transfer to the Petty cash account (mode/account mismatch) or to an inactive account** — 400. Test in Task 3 (ledger) and Task 6.
4. **A customer changed from Credit to Cash after invoicing** — existing invoices still list, print and can be paid; only new
   invoices are refused. Test in Task 6 (`CustomerNoLongerCreditCanStillPayExistingInvoices`).
5. **Tenant isolation** — an invoice id from tenant B returns 404 in tenant A. Test in Task 5.

---

## File Structure

Backend
- `database/universal/013_invoices_receipts_accounts.sql` — tables, counters, seed, permissions, grants.
- `src/CristoreServicesManagement.Domain/MoneyRules.cs` — modes, mode → kind, reference rule.
- `src/CristoreServicesManagement.Domain/InvoiceRules.cs` — line/total validation, status, numbers, oldest-first allocation.
- `src/CristoreServicesManagement.Contracts/Models.cs` — new records (below); `ReceivableView`/`ReceivablePage` replaced.
- `src/CristoreServicesManagement.Application/IApplicationStore.cs` — `Permissions.All`, `IMoneyStore`, `IInvoiceStore`;
  `Receivables` removed from `IExpenseStore`.
- `src/CristoreServicesManagement.Infrastructure.SqlServer/MoneyLedger.cs` — the only writer of `dbo.money_movement`.
- `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlMoneyStore.cs`, `SqlInvoiceStore.cs`; `SqlExpenseStore.cs` modified.
- `src/CristoreServicesManagement.Api/Program.cs` — DI + endpoints.
- Tests: `tests/CristoreServicesManagement.Tests/MoneyAccountTests.cs`, `InvoiceTests.cs`, `ReceiptTests.cs`; `ExpenseTests.cs`,
  `RulesTests.cs`, `IsolatedTenantDatabases.cs` modified.

Frontend (`frontend/src/app/`)
- `shared/pdf/pdf-renderer.service.ts` (port), `shared/pdf/pdf-preview-dialog.component.ts`.
- `features/money/money.service.ts`, `money-accounts.component.ts`, `money-account-dialog.component.ts`.
- `features/invoices/invoices.service.ts`, `invoices-page.component.ts`, `invoices-tab.component.ts`, `invoice-dialog.component.ts`,
  `payments-tab.component.ts`, `receive-payment-dialog.component.ts`, `receivables-tab.component.ts`, `invoice-pdf.ts`.
- Modified: `app.ts` (navigation), `app.routes.ts`, `features/accounts/*` (modes/account, remove receivables tab),
  `features/access/access.service.ts` (labels), `features/home/home.component.ts`, `shared/icon.component.ts`.
- Docs: `docs/UI_RULES.md` (PDF rule), `docs/modules/M12-invoices-receipts-accounts-handoff.md`, `PROGRESS.md`.

---

### Task 1: Migration 013 and permissions

**Files:**
- Create: `database/universal/013_invoices_receipts_accounts.sql`
- Modify: `src/CristoreServicesManagement.Application/IApplicationStore.cs:7` (`Permissions.All`)
- Modify: `tests/CristoreServicesManagement.Tests/IsolatedTenantDatabases.cs` (run 013 after 012)
- Modify: `frontend/src/app/features/access/access.service.ts` (permission groups)
- Test: `tests/CristoreServicesManagement.Tests/MoneyAccountTests.cs`

**Interfaces:**
- Produces tables (all `dbo`, `id int IDENTITY PK` unless stated):
  - `money_account(id, name varchar(60) unique, kind varchar(12) CHECK IN ('Cash','MobileMoney','Bank'), bankname varchar(60) NULL,
    accountnumber varchar(40) NULL, openingbalance decimal(15,2) NOT NULL DEFAULT 0, openingdate date NOT NULL, active bit NOT NULL DEFAULT 1,
    createdby varchar(45) NOT NULL, createdutc datetime2(0) NOT NULL)`; filtered unique index on `kind` WHERE `kind IN ('Cash','MobileMoney')`.
  - `money_movement(id, accountid FK, [date] date, amount decimal(15,2) CHECK <> 0, sourcekind varchar(20) CHECK IN
    ('InvoicePayment','ExpensePayment','ExpensePaidNow','Reversal'), sourceid int NOT NULL, description varchar(150) NOT NULL,
    username varchar(45) NOT NULL, recordedutc datetime2(0) NOT NULL)`; index `(accountid, [date], id)`.
  - `document_counter(kind varchar(12) PK, nextnumber int NOT NULL)` seeded `('Invoice',1),('Receipt',1)`.
  - `sales_invoice(id, number varchar(12) unique, customerid int FK dbo.customer(idcustomer), [date] date, duedate date, notes varchar(255) NULL,
    total decimal(15,2) CHECK > 0, status varchar(10) CHECK IN ('Open','Cancelled'), createdby varchar(45), createdutc datetime2(0),
    cancelledby varchar(45) NULL, cancelledutc datetime2(0) NULL, cancelreason varchar(150) NULL)`; index `(customerid, status)`.
  - `sales_invoice_line(id, invoiceid FK, serviceid int NULL FK dbo.service(idservice), description varchar(255), quantity decimal(9,2) CHECK > 0,
    unitprice decimal(15,2) CHECK >= 0, linetotal decimal(15,2))`.
  - `customer_receipt(id, number varchar(12) unique, customerid FK, [date] date, amount decimal(15,2) CHECK > 0, mode varchar(15) CHECK IN
    ('Cash','M-Pesa','Bank transfer'), accountid FK money_account, reference varchar(50) NULL, notes varchar(255) NULL, username varchar(45),
    recordedutc datetime2(0), reversedby varchar(45) NULL, reversedutc datetime2(0) NULL, reversereason varchar(150) NULL)`.
  - `customer_receipt_allocation(receiptid FK, invoiceid FK, amount decimal(15,2) CHECK > 0, PK (receiptid, invoiceid))`.
  - `monthly_expense.accountid int NULL FK money_account`, `expense_payment.accountid int NULL FK money_account`.
- Grants to `app_runtime`: SELECT, INSERT, UPDATE on `money_account`, `sales_invoice`, `customer_receipt`, `document_counter`;
  SELECT, INSERT on `money_movement`, `sales_invoice_line`, `customer_receipt_allocation`.
- `Permissions.All` gains `"invoices.read", "invoices.write", "payments.receive", "accounts.read", "accounts.write"`.
- Access labels: module `Invoices` — `invoices.read` "View invoices, payments and receivables", `invoices.write` "Create and cancel
  invoices", `payments.receive` "Receive and reverse payments"; module `Money accounts` — `accounts.read` "View money accounts",
  `accounts.write` "Add and edit money accounts".

- [ ] **Step 1: Write the failing test** `MigrationSeedsTwoDefaultAccountsCountersAndPermissionsAndReplays` in `MoneyAccountTests.cs`
  (same `[Collection("Internal tenant SQL")]` / `[InternalSqlFact]` shape as `ExpenseTests`):
  - both tenants: `SELECT name, kind FROM dbo.money_account` contains exactly `("Petty cash","Cash")` and `("Mobile money","MobileMoney")`;
  - `document_counter` has `Invoice` and `Receipt` rows;
  - `app.RolePermissions` for `user` contains the five new codes;
  - replaying the script (as `ExpenseTests` replays 012) leaves account count 2 and counters unchanged;
  - inserting a second `Cash` account fails with SqlException 2601.
- [ ] **Step 2: Run it** — FAIL (`Invalid object name 'dbo.money_account'`).
- [ ] **Step 3: Write `013_invoices_receipts_accounts.sql`** following 012's shape: throw unless 012 ran
  (`OBJECT_ID('dbo.expense_payment') IS NOT NULL`); widen both permission CHECKs with the five codes (detect with
  `definition LIKE '%accounts.write%'`); insert `user` role permissions; create tables; seed accounts only when the table is empty;
  seed counters with `NOT EXISTS`; add M11 columns; grants. Header comment lists owner decisions of 19 December 2026.
  Add the script to `IsolatedTenantDatabases` after 012; update `Permissions.All` and access labels.
- [ ] **Step 4: Run** the test and the whole suite — PASS (existing permission tests still pass).
- [ ] **Step 5: Commit** `feat(M12): migration 013 for invoices, receipts and money accounts`.

### Task 2: Domain rules

**Files:**
- Create: `src/CristoreServicesManagement.Domain/MoneyRules.cs`, `src/CristoreServicesManagement.Domain/InvoiceRules.cs`
- Modify: `src/CristoreServicesManagement.Domain/ExpenseRules.cs:12` (`PaymentModes` → `MoneyRules.Modes`)
- Test: `tests/CristoreServicesManagement.Tests/RulesTests.cs`

**Interfaces:**
- `MoneyRules.Modes : string[] = ["Cash", "M-Pesa", "Bank transfer"]`
- `MoneyRules.Mode(string? mode) : string` — trims, case-insensitive match, returns canonical; else `ArgumentException("Choose Cash, M-Pesa or Bank transfer.")`.
- `MoneyRules.KindFor(string mode) : string` — `Cash`/`MobileMoney`/`Bank`.
- `MoneyRules.Reference(string mode, string? reference) : string?` — trimmed upper-case, max 50; required for `M-Pesa` and `Bank transfer`
  (`"Enter the M-Pesa code."` / `"Enter the bank reference."`); Cash keeps an optional reference.
- `InvoiceRules.Number(string prefix, int n) : string` → `$"{prefix}-{n:000000}"`.
- `InvoiceRules.Line(decimal quantity, decimal unitPrice) : decimal` — quantity > 0 with ≤ 2 decimals, price ≥ 0 with ≤ 2 decimals,
  returns `Math.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero)`.
- `InvoiceRules.Status(bool cancelled, decimal total, decimal paid, DateTime dueDate, DateTime today) : string` —
  `Cancelled` | `Paid` (paid ≥ total) | `Overdue` (due < today) | `Part paid` (paid > 0) | `Unpaid`.
- `InvoiceRules.Allocate(decimal amount, IReadOnlyList<(int InvoiceId, decimal Balance)> oldestFirst) : IReadOnlyList<(int InvoiceId, decimal Amount)>`
  — fills each balance in order; throws `ArgumentException("The payment is more than the customer owes on invoices.")` when amount > sum.

- [ ] **Step 1: Write failing tests** in `RulesTests.cs`: `MoneyModesMapToAccountKinds` (`"m-pesa"` → `"M-Pesa"` → `MobileMoney`; `"Cheque"` throws;
  M-Pesa without reference throws; `" qk12ab "` → `"QK12AB"`); `InvoiceStatusAndNumbers` (`Number("INV",42)=="INV-000042"`;
  status cases: cancelled wins, `(100,100)` Paid even when overdue, `(100,0, due yesterday)` Overdue, `(100,40, due tomorrow)` Part paid);
  `AllocateFillsOldestFirst` (`Allocate(150, [(1,100),(2,100)])` → `[(1,100),(2,50)]`; `Allocate(201, …)` throws; zero-balance rows are skipped);
  `LineRejectsBadQuantities` (`Line(0,10)`, `Line(1.005m,10)`, `Line(1,-1)` throw; `Line(2.5m, 99.99m) == 249.98m`).
- [ ] **Step 2: Run** — FAIL (types missing).
- [ ] **Step 3: Implement** both classes; point `ExpenseRules.PaymentModes` usages at `MoneyRules.Modes`.
- [ ] **Step 4: Run** rules tests — PASS. (Expense integration tests using `"Bank"`/`"Cheque"` are fixed in Task 4.)
- [ ] **Step 5: Commit** `feat(M12): money and invoice rules`.

### Task 3: Money accounts store, ledger and API

**Files:**
- Create: `src/CristoreServicesManagement.Infrastructure.SqlServer/MoneyLedger.cs`, `SqlMoneyStore.cs`
- Modify: `Contracts/Models.cs`, `Application/IApplicationStore.cs`, `Api/Program.cs`
- Test: `tests/CristoreServicesManagement.Tests/MoneyAccountTests.cs`

**Interfaces:**
- Contracts:
  - `MoneyAccountView(int Id, string Name, string Kind, string? BankName, string? AccountNumber, decimal OpeningBalance, DateTime OpeningDate, bool Active, decimal Balance, string Version)`
  - `MoneyAccountInput(string? Name, string? BankName, string? AccountNumber, decimal OpeningBalance, DateTime OpeningDate, bool Active)`
  - `MoneyAccountUpdate(string? Version, MoneyAccountInput Changes)`
  - `MoneyMovementView(int Id, DateTime Date, string Description, decimal In, decimal Out, decimal Balance, string SourceKind, int SourceId, string Username)`
  - `MoneyMovementPage(IReadOnlyList<MoneyMovementView> Items, int Total, decimal OpeningBalance, decimal Balance)` — newest first, `Balance` per row is the running balance after that row.
- `IMoneyStore`: `Accounts(CancellationToken)`, `Account(int id, CancellationToken)`, `CreateBankAccount(MoneyAccountInput, Actor, CancellationToken)`,
  `UpdateAccount(int id, MoneyAccountUpdate, Actor, CancellationToken)`, `Movements(int id, int skip, int take, CancellationToken)`.
- `MoneyLedger` (internal static):
  - `Task<(int Id, string Name)> AccountFor(SqlConnection c, DbTransaction tx, string mode, int? accountId, CancellationToken ct)` —
    Cash/M-Pesa ignore `accountId` and return the active account of that kind; Bank transfer requires `accountId` of an active `Bank`
    account, else `ArgumentException("Choose an active bank account.")`.
  - `Task Record(SqlConnection c, DbTransaction tx, int accountId, DateTime date, decimal amount, string sourceKind, int sourceId, string description, string username, CancellationToken ct)`.
- Endpoints: `GET /api/money-accounts` (`accounts.read`, also allowed for `expenses.pay` and `payments.receive` callers — register a policy
  `money-accounts.list` = any of the three), `GET /api/money-accounts/{id}/movements?skip&take` (`accounts.read`),
  `POST /api/money-accounts` (`accounts.write`, creates kind `Bank`), `PUT /api/money-accounts/{id}` (`accounts.write`).

- [ ] **Step 1: Failing tests** `BankAccountsAreAddedEditedAndDefaultsAreProtected`: create bank `"KCB MAIN"` opening 5000 → 201, Kind `Bank`, Balance 5000;
  duplicate name (any case) → 400; rename Petty cash → 400; deactivate Mobile money → 400; change Petty cash opening balance to 300 → 200, Balance 300;
  stale version → 409; user without `accounts.write` → 403. And `BalanceIsOpeningPlusMovements`: insert two movements via SQL (+200, -50),
  `GET movements` → Balance 5150, rows newest first with running balances 5150, 5200.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement** store, ledger, DI line, endpoints. Audit `MoneyAccountCreated` / `MoneyAccountUpdated` like M11.
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** `feat(M12): money accounts with balances and movements`.

### Task 4: Expense payments use money accounts

**Files:**
- Modify: `Contracts/Models.cs` (`ExpenseInput` and `ExpensePaymentInput` gain trailing `int? AccountId = null`; `ExpensePaymentView` and `ExpenseView` gain `string? AccountName`)
- Modify: `Infrastructure.SqlServer/SqlExpenseStore.cs` (create paid-now, pay bill)
- Test: `tests/CristoreServicesManagement.Tests/ExpenseTests.cs`

**Interfaces:**
- Consumes `MoneyLedger.AccountFor`, `MoneyLedger.Record`, `MoneyRules.Mode`.
- Paid-now expense: stores `paymentmode` canonical and `accountid`; ledger `ExpensePaidNow`, amount `-Amount`, description `"Expense: {type}{ – memo}"`.
- Bill payment: stores `accountid` on `expense_payment`; ledger `ExpensePayment`, amount `-payment`, description `"Bill payment: {supplier or type}"`.
- Reading old rows with `Bank`/`Cheque` modes still works (no validation on read).

- [ ] **Step 1: Update/extend tests**: change existing `"Bank"` uses to `"Bank transfer"` with an `AccountId`; add `ExpensePaymentsMoveMoneyOutOfTheirAccount`:
  paid-now 1,000 Cash → Petty cash balance −1,000 and expense shows `AccountName "Petty cash"`; bill payment 400 M-Pesa → Mobile money −400;
  `"Cheque"` → 400; Bank transfer without account → 400; Bank transfer to Petty cash id → 400.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement** inside the existing transactions.
- [ ] **Step 4: Run** the whole suite — PASS.
- [ ] **Step 5: Commit** `feat(M12): expense payments use money accounts`.

### Task 5: Invoices store and API

**Files:**
- Create: `Infrastructure.SqlServer/SqlInvoiceStore.cs`
- Modify: `Contracts/Models.cs`, `Application/IApplicationStore.cs`, `Api/Program.cs`
- Test: `tests/CristoreServicesManagement.Tests/InvoiceTests.cs`

**Interfaces:**
- Contracts:
  - `CreditCustomerView(int Id, string Account, string Name, string? Contact, string? EstateName, string HouseNo, decimal InvoiceBalance)`
  - `InvoiceLineInput(int? ServiceId, string? Description, decimal Quantity, decimal UnitPrice)`
  - `InvoiceInput(int CustomerId, DateTime Date, DateTime? DueDate, string? Notes, IReadOnlyList<InvoiceLineInput>? Lines)`
  - `InvoiceLineView(int Id, int? ServiceId, string Description, decimal Quantity, decimal UnitPrice, decimal Total)`
  - `InvoicePaymentView(int ReceiptId, string ReceiptNumber, DateTime Date, decimal Amount, string Mode, bool Reversed)`
  - `InvoiceView(int Id, string Number, int CustomerId, string CustomerAccount, string CustomerName, DateTime Date, DateTime DueDate, string? Notes,
    decimal Total, decimal Paid, decimal Balance, string Status, string Username, string? CancelReason, IReadOnlyList<InvoiceLineView> Lines,
    IReadOnlyList<InvoicePaymentView> Payments, string Version)` — list rows carry empty `Lines`/`Payments`.
  - `InvoicePage(IReadOnlyList<InvoiceView> Items, int Total, decimal TotalAmount, decimal TotalBalance)`
  - `InvoiceCancelInput(string? Version, string? Reason)`
  - `PrintHeader(string Name, string Address, string Contact, string Email, string Footer1, string Footer2)` (from `dbo.company_details`, as M06 reads it)
  - `InvoicePrintView(PrintHeader Company, InvoiceView Invoice, string? CustomerContact, string? EstateName, string HouseNo)`
- `IInvoiceStore` (this task): `CreditCustomers(string? search, CancellationToken)` (max 20), `Invoices(string? search, string? status, int? customerId,
  DateTime? from, DateTime? to, int skip, int take, CancellationToken)` (status: `all|unpaid|paid|overdue|cancelled`),
  `Invoice(int id, CancellationToken)`, `CreateInvoice(InvoiceInput, Actor, CancellationToken)`, `CancelInvoice(int id, InvoiceCancelInput, Actor, CancellationToken)`,
  `InvoicePrint(int id, CancellationToken)`.
- Paid = sum of allocations whose receipt is not reversed. Line description defaults to the service name when blank; max 255.
- Endpoints: `GET /api/credit-customers` (`invoices.read`), `GET /api/invoices`, `GET /api/invoices/{id}`, `GET /api/invoices/{id}/print` (`invoices.read`),
  `POST /api/invoices` (`invoices.write`, 201), `POST /api/invoices/{id}/cancel` (`invoices.write`).
- Audit: `InvoiceCreated`, `InvoiceCancelled`.

- [ ] **Step 1: Failing tests:**
  - `OnlyActiveCreditCustomersCanBeInvoiced` — Cash customer → 400 "Only credit customers can be invoiced."; `Invoice` category → 201;
    inactive credit customer → 400; `credit-customers?search=` lists credit only.
  - `InvoiceTotalsNumbersAndDefaults` — two lines (service line with blank description, qty 2 × 350.50; free line 1 × 100) → Total 801.00,
    first description = service name, `DueDate = Date + 30`, `Status "Unpaid"`, numbers consecutive (`INV-n`, `INV-n+1`); future date → 400;
    due before date → 400; no lines → 400.
  - `UnpaidInvoiceCanBeCancelledWithAReason` — no reason → 400; cancel → `Status "Cancelled"`, `Balance 0`; cancel again → 400; stale version → 409.
  - `PrintIncludesCompanyHeaderForInvoiceReaders` — user with only `invoices.read` gets `Company.Name` equal to `company_details` name; `settings.read` not needed.
  - `InvoicesAreTenantIsolated` — id created in tenant B → 404 in tenant A.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement** store + endpoints. Take the number with
  `UPDATE dbo.document_counter WITH (UPDLOCK, HOLDLOCK) SET nextnumber = nextnumber + 1 OUTPUT deleted.nextnumber WHERE kind = 'Invoice'`.
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** `feat(M12): invoices for credit customers`.

### Task 6: Payments received, reversal and invoice receivables

**Files:**
- Modify: `Infrastructure.SqlServer/SqlInvoiceStore.cs`, `SqlExpenseStore.cs` (remove `Receivables`), `Contracts/Models.cs`,
  `Application/IApplicationStore.cs`, `Api/Program.cs`
- Test: `tests/CristoreServicesManagement.Tests/ReceiptTests.cs`; `ExpenseTests.cs` (drop the old receivables assertions)

**Interfaces:**
- Contracts:
  - `ReceiptAllocationInput(int InvoiceId, decimal Amount)`
  - `ReceiptInput(int CustomerId, DateTime Date, decimal Amount, string? Mode, int? AccountId, string? Reference, string? Notes, IReadOnlyList<ReceiptAllocationInput>? Allocations)` — `null` Allocations = oldest first (by invoice date, then id).
  - `ReceiptAllocationView(int InvoiceId, string InvoiceNumber, decimal Amount)`
  - `ReceiptView(int Id, string Number, int CustomerId, string CustomerAccount, string CustomerName, DateTime Date, decimal Amount, string Mode,
    int AccountId, string AccountName, string? Reference, string? Notes, string Username, bool Reversed, string? ReverseReason,
    IReadOnlyList<ReceiptAllocationView> Allocations, string Version)`
  - `ReceiptPage(IReadOnlyList<ReceiptView> Items, int Total, decimal TotalAmount)`
  - `ReceiptReverseInput(string? Version, string? Reason)`
  - `ReceiptPrintView(PrintHeader Company, ReceiptView Receipt)`
  - Replace M11 `ReceivableView`/`ReceivablePage` with `ReceivableView(int CustomerId, string Account, string Name, string? Contact, string? EstateName,
    string HouseNo, int Invoices, decimal Balance, decimal Overdue, DateTime OldestDate)` and `ReceivablePage(IReadOnlyList<ReceivableView> Items, int Total, decimal TotalBalance, decimal TotalOverdue)`.
- `IInvoiceStore` adds: `Receipts(string? search, int? customerId, DateTime? from, DateTime? to, int skip, int take, CancellationToken)`,
  `Receipt(int id, CancellationToken)`, `ReceivePayment(ReceiptInput, Actor, CancellationToken)`, `ReverseReceipt(int id, ReceiptReverseInput, Actor, CancellationToken)`,
  `ReceiptPrint(int id, CancellationToken)`, `Receivables(string? search, int skip, int take, CancellationToken)` (open invoices with balance > 0, grouped by customer, largest balance first).
- Receive: lock the customer's open invoices (`UPDLOCK, HOLDLOCK`), compute balances, validate explicit allocations (each invoice belongs to
  the customer, is Open, amount ≤ its balance, sum = Amount) or call `InvoiceRules.Allocate`; take `RCT` number; insert receipt + allocations;
  `MoneyLedger.Record(..., +Amount, "InvoicePayment", receiptId, "Payment {RCT} from {customer}")`. Customer need not still be Credit.
- Reverse: reason required; refuse if already reversed; set reversed fields; `MoneyLedger.Record(..., -Amount, "Reversal", receiptId, "Reversed {RCT}: {reason}")`.
- Endpoints: `GET /api/receipts`, `GET /api/receipts/{id}`, `GET /api/receipts/{id}/print`, `GET /api/receivables` (all `invoices.read`);
  `POST /api/receipts` (`payments.receive`, 201), `POST /api/receipts/{id}/reverse` (`payments.receive`). Audit `PaymentReceived`, `PaymentReversed`.

- [ ] **Step 1: Failing tests:**
  - `PaymentIsAppliedOldestFirstAndMovesMoneyIn` — invoices 500 (older) and 300; receive 600 M-Pesa ref `qk1` → allocations `[(older,500),(newer,100)]`,
    statuses Paid / Part paid, Mobile money balance +600, reference `"QK1"`.
  - `ExplicitAllocationsMustMatchTheAmount` — sum ≠ amount → 400; invoice of another customer → 400; amount above invoice balance → 400.
  - `OverpaymentAndBadModesAreRefused` — amount > owed → 400; Cheque → 400; Bank transfer without account / to Petty cash / to inactive bank → 400; M-Pesa without reference → 400.
  - `ReversalRestoresBalancesAndAllowsCancel` — reverse without reason → 400; reverse → invoice back to Unpaid, account balance back, movement `Reversal`;
    reverse again → 400; then cancel invoice → 200. Cancel before reversal → 400 "Reverse its payments first."
  - `ConcurrentPaymentsCannotOverpayAnInvoice` — two parallel 400 payments against one 500 invoice → one 201, one 400; paid = 400.
  - `CustomerNoLongerCreditCanStillPayExistingInvoices` — set category `Cash` via SQL after invoicing → receive 201, new invoice 400.
  - `ReceivablesListInvoiceBalancesOnly` — customer with `currentbalance > 0` and no invoices is absent; invoiced customer shows Invoices 2, Balance, Overdue.
  - `ReceivingNeedsPaymentsReceive` — user without `payments.receive` → 403 on POST; with only `invoices.read` → 200 on GET receipts.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** whole suite — PASS.
- [ ] **Step 5: Commit** `feat(M12): receive and reverse payments, receivables from invoices`.

### Task 7: Shared PDF renderer and UI rule

**Files:**
- Modify: `frontend/package.json` (`"jspdf": "^2.5.2"`, `"jspdf-autotable": "^3.8.4"`, then `npm install`)
- Create: `frontend/src/app/shared/pdf/pdf-renderer.service.ts`, `frontend/src/app/shared/pdf/pdf-preview-dialog.component.ts`
- Modify: `docs/UI_RULES.md:65`

**Interfaces:**
- Port from `D:\project\SpaSalon\CristoreSalonSpa\frontend\src\app\core\services\pdf-document-renderer.service.ts` (read-only reference):
  `resolveAutoTable`, `createDocument` (dynamic imports), `drawHeader`, `drawTitle`, `drawMeta`, `drawFooter`, `finish`, `afterTable`,
  `numericColumnStyles`, `newPageIfNeeded`, `formatMoney`, `slug`, `renderTableReport`. Leave out receipts/thermal/barcodes/branches/tills.
- Exports:
  - `PdfHeader { name: string; address: string; contact: string; email: string; footer1: string; footer2: string }`
  - `RenderedPdf { blob: Blob; fileName: string }`
  - `PdfTableReport { header: PdfHeader; title: string; subtitle?: string; meta?: [string, string][]; head: string[]; body: string[][]; foot?: string[];
    numericColumns?: number[]; orientation?: 'portrait' | 'landscape'; fileName: string }`
  - `PdfDocumentSpec { header: PdfHeader; title: string; meta: [string, string][]; partyTitle: string; partyLines: string[]; head: string[]; body: string[][];
    numericColumns: number[]; totals: [string, string][]; notes?: string; fileName: string }`
  - `PdfRendererService.renderTableReport(r: PdfTableReport): Promise<RenderedPdf>`, `PdfRendererService.renderDocument(d: PdfDocumentSpec): Promise<RenderedPdf>`
    (masthead, title, meta, "Bill to" block, items table, right-aligned totals, notes, footer lines on every page).
  - `PdfPreviewDialogComponent` — inputs `pdf: RenderedPdf | null`; shows the blob in an `<iframe>` (object URL revoked on close), buttons Download, Print, Close.
- UI rule text replacing line 65: "All PDFs (invoices, receipts) and reports use the shared jsPDF renderer in `frontend/src/app/shared/pdf`
  (ported from the salon frontend, owner decision 19 December 2026). Report data comes from the API; the PDF is drawn in the browser."

- [ ] **Step 1:** Install packages; port the service; build the preview dialog.
- [ ] **Step 2: Run** `npx ng build --configuration development` — succeeds, jspdf in a lazy chunk (not in `main`).
- [ ] **Step 3:** Update `docs/UI_RULES.md`.
- [ ] **Step 4: Commit** `feat(M12): shared jsPDF renderer and PDF rule`.

### Task 8: Money accounts screen and expense dialogs

**Files:**
- Create: `frontend/src/app/features/money/money.service.ts`, `money-accounts.component.ts`, `money-account-dialog.component.ts`
- Modify: `features/accounts/accounts.service.ts` (`PAYMENT_MODES = ['Cash', 'M-Pesa', 'Bank transfer']`, `accountId` on inputs, `accountName` on views),
  `features/accounts/expense-dialog.component.ts`, `features/accounts/pay-dialog.component.ts`, `app.ts` (Accounts ▾ gains "Money accounts" `/accounts/money`, grant `accounts.read`),
  `app.routes.ts`, `shared/icon.component.ts` (`bank` icon), `features/home/home.component.ts` (card text)

**Interfaces:**
- `MoneyService`: `accounts(): Promise<MoneyAccount[]>`, `create(input)`, `update(id, version, input)`, `movements(id, skip, take): Promise<MoneyMovementPage>`; TS types mirror Task 3 contracts in camelCase.
- Mode selector component behaviour (both expense dialogs and later the receive dialog): when mode = `Bank transfer` show an "Account" select of active Bank accounts
  (required); Cash/M-Pesa show the fixed account name as read-only text; reference required for M-Pesa and Bank transfer; show "Balance after: X" (red when < 0).
  Put it in `features/money/payment-mode-fields.component.ts` with inputs `form: FormGroup` (controls `paymentMode`, `accountId`, `reference`), `amount: number`, `direction: 'in' | 'out'`.

- [ ] **Step 1:** Implement service, screen (table: name, kind, bank/number, balance, active; New bank account; row → dialog with details + movements, 15-row pager),
  dialog, shared mode fields; wire into expense and pay dialogs.
- [ ] **Step 2: Run** frontend build — succeeds.
- [ ] **Step 3: Commit** `feat(M12): money accounts screen and account-aware expense payments`.

### Task 9: Invoices screens and invoice PDF

**Files:**
- Create: `features/invoices/invoices.service.ts`, `invoices-page.component.ts`, `invoices-tab.component.ts`, `invoice-dialog.component.ts`, `invoice-pdf.ts`
- Modify: `app.ts` (Customers ▾: Customers, Invoices `/customers/invoices` `invoices.read`, Payments received `/customers/payments` `invoices.read`,
  Receivables `/customers/receivables` now `invoices.read`), `app.routes.ts` (`data.view`: `invoices` | `payments` | `receivables`, permissionGuard),
  `features/accounts/accounts.component.ts` + `receivables-tab.component.ts` (remove receivables from Accounts)

**Interfaces:**
- `InvoicesService`: `creditCustomers(search)`, `invoices(filter, skip, take)`, `invoice(id)`, `create(input)`, `cancel(id, version, reason)`, `invoicePrint(id)`,
  `receipts(...)`, `receipt(id)`, `receive(input)`, `reverse(id, version, reason)`, `receiptPrint(id)`, `receivables(search, skip, take)`; types mirror Tasks 5–6.
- `invoice-pdf.ts`: `invoicePdf(p: InvoicePrint): PdfDocumentSpec` (title `INVOICE`, meta Invoice no / Date / Due date / Status, party "Bill to": name, account,
  contact, estate · house; columns Description, Qty, Unit price, Amount; totals Total / Paid / Balance due; notes; fileName `invoice-INV-000001`) and
  `receiptPdf(p: ReceiptPrint): PdfDocumentSpec` (title `PAYMENT RECEIPT`, meta Receipt no / Date / Mode / Reference / Account; columns Invoice, Amount applied; totals Amount received).
- Invoices tab: filters (search, status, from/to), totals strip (count, total, balance), table (No., Date, Customer, Total, Paid, Balance, Status badge), 15-row pager,
  **New invoice** (`invoices.write`). Invoice dialog modes: `new` (customer search-select of credit customers, date, due date auto +30 editable, lines grid with service select
  that fills description/price, qty, price, line total, remove; add line; notes textarea; running total; Save) and `view` (details, lines, payments, buttons
  Print / Download via `PdfPreviewDialogComponent`, Cancel invoice with reason when Unpaid and `invoices.write`). After Save, switch to `view` of the new invoice.

- [ ] **Step 1:** Implement.
- [ ] **Step 2: Run** frontend build — succeeds.
- [ ] **Step 3: Commit** `feat(M12): invoices screens with PDF`.

### Task 10: Payments received and receivables screens

**Files:**
- Create: `features/invoices/payments-tab.component.ts`, `receive-payment-dialog.component.ts`, `receivables-tab.component.ts`

**Interfaces:**
- Consumes `InvoicesService`, `PaymentModeFieldsComponent` (`direction: 'in'`), `receiptPdf`, `PdfPreviewDialogComponent`.
- Payments tab: search/date filters, table (No., Date, Customer, Amount, Mode, Account, Reference, status Reversed badge), pager, **Receive payment** (`payments.receive`);
  row → receipt view (allocations, Print, Reverse with reason when `payments.receive` and not reversed).
- Receive payment dialog: customer select (credit customers with `invoiceBalance > 0`, or preset from Receivables), date, amount (defaults to total owed), mode fields,
  notes; invoice list with balance and "Apply" amount auto-filled oldest-first and editable; footer shows "Unapplied: X" and blocks Save unless 0. After Save offer Print receipt.
- Receivables tab: search, totals strip (customers, balance, overdue), table (Account, Name, Contact, Estate/House, Invoices, Oldest, Balance, Overdue), pager,
  row button **Receive** (`payments.receive`) opening the dialog preset to that customer.

- [ ] **Step 1:** Implement.
- [ ] **Step 2: Run** frontend build — succeeds.
- [ ] **Step 3: Commit** `feat(M12): payments received and invoice receivables`.

### Task 11: Handoff and full verification

**Files:**
- Create: `docs/modules/M12-invoices-receipts-accounts-handoff.md` (MODULE_HANDOFF_TEMPLATE shape: decisions, tables, endpoints, permissions, tests run, owner checklist)
- Modify: `PROGRESS.md`

- [ ] **Step 1: Run** full backend suite — all pass (record the count).
- [ ] **Step 2: Run** frontend build — succeeds.
- [ ] **Step 3:** Restart the Development API (durably allowed) with the SMS cipher variables loaded from User scope, so migration 013 applies to tenant databases; confirm
  in its log that 013 applied for both tenants and that `SELECT name FROM dbo.money_account` shows the two seeded accounts (read-only check).
- [ ] **Step 4:** Write the owner checklist: create bank account; create invoice for a credit customer (and see a Cash customer refused); print/download PDF; receive a split
  payment by each mode; reverse a payment; cancel an unpaid invoice; pay an expense from each mode and see account balances; Receivables shows invoices only.
- [ ] **Step 5: Commit** `docs(M12): handoff and progress`.
