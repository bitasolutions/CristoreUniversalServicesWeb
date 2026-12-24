# M-Pesa automation — Part 1 (customer numbers, settings, account-number SMS, automation log) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Customers get an ID number and a company-prefixed running system account number (K1, K2…), staff can SMS a
customer (or many) their number, and every automatic action is written to an automation log with its own screen.

**Architecture:** One additive tenant migration (022) adds the columns, a `SysAccount` counter row and
`dbo.automation_log`. A small `SystemAccountRules` domain class owns prefix/number/ID rules. New stores
(`SqlAutomationStore`) serve automation settings, number assignment and the log; `SqlCustomerStore` and the M19 SMS
reminder rendering gain the new fields/tokens. Angular gets an "Automation" settings dialog, customer-form fields, a send
button, and an "Automation log" screen.

**Tech Stack:** .NET 10 minimal API, Dapper, SQL Server 2014; xUnit internal SQL tests (isolated databases); Angular 22
standalone/zoneless signals, Tailwind 4, Syncfusion grid.

**Spec:** `docs/superpowers/specs/2026-12-24-mpesa-automation-design.md` — sections A, F, G (Part 1 of the build order).

## Global Constraints

- Additive numbered migration only: `database/universal/022_customer_numbers_automation_log.sql`. Never edit 001–021.
- SQL Server 2014: no `STRING_AGG`, no `CREATE OR ALTER`; guard every DDL with `IF COL_LENGTH(...) IS NULL` / `OBJECT_ID` so replay is safe.
- Grants go to `app_runtime` inside `IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL`.
- Tenant isolation: every store opens connections through `ITenantConnectionFactory`; nothing reads another tenant.
- System account number = company letter(s) + running number, e.g. `K1`; prefix 1–5 letters A–Z, stored upper-case; **locked once any number is issued**; numbers **never reused**.
- Existing customers are numbered in `idcustomer` order; rerunning numbers only those without one.
- ID number: optional unless setting **Require ID number**; unique per company; blank stored as NULL.
- Matching form of a number: upper-case, spaces and hyphens removed (`k 12` → `K12`).
- SMS only (no WhatsApp). Template placeholders follow the desktop `<…>` style: new tokens `<SysAcc>` and `<Paybill>`.
- Times stored UTC, shown in EAT (`BusinessTime`). Phone numbers in test output are synthetic.
- Keep `src/CristoreServicesManagement.Api/appsettings.Development.json` out of commits. CRLF working copies: stage with `git -c core.autocrlf=true add`.
- Backend test command (from repo root, Git Bash): `dotnet test tests/CristoreServicesManagement.Tests --artifacts-path <scratch>/testbuild --filter <Filter>` with `CRISTORE_INTERNAL_SQL_ADMIN` and `CRISTORE_INTERNAL_SOURCE_ROOT` set (see `docs/` test notes); afterwards no `CristoreServicesManagement_Internal_%` database may remain.
- Frontend checks (from `frontend/`): `npx tsc -p tsconfig.app.json --noEmit --noUnusedLocals --noUnusedParameters` then `npm run build -- --configuration development`.

## Review Focus

1. Two staff assign numbers / create customers at the same moment → no duplicate system number (counter row locked `UPDLOCK, HOLDLOCK`; unique filtered index backs it). Test in Task 3.
2. Prefix change attempted after numbers exist → refused with a clear message, numbers untouched. Test in Task 3.
3. ID number typed with spaces or in lower case, or blank → stored trimmed/upper-case, blank becomes NULL so blanks never collide. Test in Task 4.
4. Customer edit from an old browser copy that predates IdNo (Original.IdNo null vs stored null) → no false "changed since you opened it". Test in Task 4.
5. Account-number SMS for a customer with no number, SMS not allowed, or no template → refused with a reason and logged as `skipped`, nothing sent. Test in Task 5.

---

### Task 1: Migration 022 and `SystemAccountRules`

**Files:**
- Create: `database/universal/022_customer_numbers_automation_log.sql`
- Create: `src/CristoreServicesManagement.Domain/SystemAccountRules.cs`
- Modify: `tests/CristoreServicesManagement.Tests/IsolatedTenantDatabases.cs` (add `await Script(connection, "database/universal/022_customer_numbers_automation_log.sql");` after the 021 line)
- Test: `tests/CristoreServicesManagement.Tests/SystemAccountTests.cs`

**Interfaces:**
- Produces (SQL):
  - `dbo.customer.IdNo nvarchar(30) NULL`, `dbo.customer.SystemAccountNo varchar(20) NULL`; filtered unique indexes `UX_customer_IdNo` (`WHERE IdNo IS NOT NULL`) and `UX_customer_SystemAccountNo` (`WHERE SystemAccountNo IS NOT NULL`).
  - `dbo.company_details.AccountPrefix varchar(5) NULL`, `dbo.company_details.RequireIdNo bit NOT NULL DEFAULT 0`.
  - `dbo.document_counter` row `kind='SysAccount', nextnumber=1` (insert only if absent).
  - `dbo.automation_log(id bigint IDENTITY PK, recordedutc datetime2 NOT NULL, kind varchar(20) NOT NULL, status varchar(10) NOT NULL CHECK IN ('done','skipped','failed'), customerid int NULL, account varchar(45) NULL, phone varchar(20) NULL, reference varchar(50) NULL, message nvarchar(400) NOT NULL, actorid bigint NULL)`; index on `(recordedutc DESC)`. Grants: `SELECT, INSERT` to `app_runtime`. (customer/company_details/document_counter grants already exist from 005/007/013.)
- Produces (C#) in `SystemAccountRules`:
  - `string NormalizePrefix(string? prefix)` — trim, upper; 1–5 letters A–Z else `ArgumentException("Company letter: use 1 to 5 letters A to Z.")`.
  - `string Format(string prefix, int number)` → `$"{prefix}{number}"`.
  - `string Match(string? value)` — upper-case, remove spaces and `-`; `""` for null.
  - `string? NormalizeIdNo(string? value)` — trim, upper, remove inner spaces; null when blank; >30 chars or non-`[A-Z0-9/-]` → `ArgumentException("ID number: up to 30 letters, digits, / or -.")`.

- [ ] **Step 1: Write failing tests** in `SystemAccountTests.cs` (plain `[Fact]`s, no database for the rules; one `[Collection("Internal tenant SQL")]` fact for the schema):
  - `NormalizePrefix(" k ") == "K"`; `NormalizePrefix("KW1")` throws; `NormalizePrefix("")` throws; `NormalizePrefix("ABCDEF")` throws.
  - `Format("K", 12) == "K12"`; `Match("k 1-2") == "K12"`; `NormalizeIdNo(" 12 345 ") == "12345"`; `NormalizeIdNo("  ")` is null.
  - `Migration022_AddsColumnsCounterAndLog`: on `databases.TenantA`, `COL_LENGTH('dbo.customer','SystemAccountNo')`, `COL_LENGTH('dbo.customer','IdNo')`, `COL_LENGTH('dbo.company_details','AccountPrefix')` are not null; `SELECT nextnumber FROM dbo.document_counter WHERE kind='SysAccount'` = 1; `OBJECT_ID('dbo.automation_log')` not null; inserting two customers with the same non-null `IdNo` throws `SqlException`, two NULL `IdNo` succeed.
- [ ] **Step 2: Run** `--filter FullyQualifiedName~SystemAccountTests` — Expected: compile failure / FAIL (rules and migration missing).
- [ ] **Step 3: Write the migration and `SystemAccountRules`** as specified above.
- [ ] **Step 4: Run** the same filter — Expected: PASS; leftover test databases = 0.
- [ ] **Step 5: Commit** `feat(automation): migration 022 customer numbers and automation log`.

### Task 2: Automation log store and API

**Files:**
- Create: `src/CristoreServicesManagement.Application/IAutomation.cs`
- Create: `src/CristoreServicesManagement.Contracts/Automation.cs`
- Create: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlAutomationStore.cs` (log part)
- Modify: `src/CristoreServicesManagement.Api/Program.cs` (DI registration next to the other stores; endpoint)
- Test: `tests/CristoreServicesManagement.Tests/AutomationLogTests.cs`

**Interfaces:**
- Produces:
  - `record AutomationLogEntry(string Kind, string Status, int? CustomerId, string? Account, string? Phone, string? Reference, string Message, long? ActorId)`
  - `record AutomationLogView(long Id, DateTime RecordedUtc, string Kind, string Status, int? CustomerId, string? Account, string? CustomerName, string? Phone, string? Reference, string Message)`
  - `record AutomationLogPage(IReadOnlyList<AutomationLogView> Items, int Total)`
  - `interface IAutomationLog { Task Write(AutomationLogEntry entry, CancellationToken ct); }` (Application layer).
  - `internal static class AutomationLogSql { Task Write(SqlConnection c, DbTransaction? tx, AutomationLogEntry entry, TimeProvider clock, CancellationToken ct); }` in `SqlAutomationStore.cs`, so other stores log inside their own transaction.
  - `interface IAutomationStore { Task<AutomationLogPage> Log(DateTime? from, DateTime? to, string? kind, string? search, int skip, int take, CancellationToken ct); }`
  - Kinds (constants in `AutomationKinds`): `"numbers"`, `"account-sms"` (Part 1); later parts add `"intake"`, `"match"`, `"receipt"`, `"reminder"`, `"pull"`.
  - `GET /api/automation-log?from&to&kind&search&skip&take` → `AutomationLogPage`, authorization `"settings.read"`. `from`/`to` are EAT business dates (inclusive), default today; take clamped 1–100; search matches account, name, phone, reference, message.
- [ ] **Step 1: Failing tests** (`[Collection("Internal tenant SQL")]`, host pattern as in `SmsReminderTests.Start`): write 3 entries via `IAutomationLog` (two today EAT, one yesterday); `GET` with default dates returns 2, newest first; `kind=account-sms` filters; `search` on account works; a user without `settings.read` gets 403; an entry written in TenantA is not returned when signed in to TenantB.
- [ ] **Step 2: Run** `--filter FullyQualifiedName~AutomationLogTests` — Expected: FAIL.
- [ ] **Step 3: Implement** store + endpoint (`CustomerName` via `LEFT JOIN dbo.customer`).
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat(automation): automation log store and endpoint`.

### Task 3: Automation settings and number assignment

**Files:**
- Modify: `src/CristoreServicesManagement.Contracts/Automation.cs`, `src/CristoreServicesManagement.Application/IAutomation.cs`, `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlAutomationStore.cs`, `src/CristoreServicesManagement.Api/Program.cs`
- Test: `tests/CristoreServicesManagement.Tests/AutomationSettingsTests.cs`

**Interfaces:**
- Consumes: `SystemAccountRules.NormalizePrefix/Format`, `AutomationLogSql.Write` (Task 1–2).
- Produces:
  - `record AutomationSettingsView(string? AccountPrefix, bool PrefixLocked, bool RequireIdNo, int NextNumber, int CustomersWithoutNumber, string Version)` — `PrefixLocked` = counter `nextnumber > 1` or any customer has `SystemAccountNo`. `Version` = opaque token over `AccountPrefix|RequireIdNo|nextnumber` (same stale-check pattern as `SqlSettingsStore`).
  - `record AutomationSettingsInput(string? AccountPrefix, bool RequireIdNo)`; `record AutomationSettingsUpdate(string? Version, AutomationSettingsInput Changes)`
  - `record AssignNumbersResult(int Assigned, string? First, string? Last, AutomationSettingsView Settings)`
  - `IAutomationStore.Settings(ct)`, `SaveSettings(AutomationSettingsUpdate, Actor, ct)`, `AssignNumbers(Actor, ct)`
  - `GET /api/settings/automation` (`settings.read`), `PUT /api/settings/automation` (`settings.write`), `POST /api/settings/automation/assign-numbers` (`settings.write`).
  - Internal helper `internal static Task<string?> NextSystemAccount(SqlConnection c, DbTransaction tx, CancellationToken ct)` on `SqlAutomationStore`: null when no prefix set; otherwise locks the `SysAccount` row (`UPDLOCK, HOLDLOCK`), returns `Format(prefix, next)` and increments. Used by Task 4.
- Rules: saving a different prefix when `PrefixLocked` → `ArgumentException("The company letter cannot change after account numbers have been issued.")`; stale Version → `ConcurrencyConflictException`; `AssignNumbers` with no prefix → `ArgumentException("Set the company letter first.")`. AssignNumbers in one transaction: lock counter; number customers with `SystemAccountNo IS NULL` by `ROW_NUMBER() OVER (ORDER BY idcustomer)` as `prefix + (next + rn - 1)`; advance counter by the count; write one `numbers` log entry (`done`, message `"Assigned K1–K1780 (1780 customers)"`) and an `app.AuditEvents` row. Zero customers → result `Assigned=0`, log `skipped`.
- [ ] **Step 1: Failing tests:** set prefix `k` → view shows `K`, unlocked; assign over 3 customers created in idcustomer order → `K1,K2,K3`, counter 4, one log row; add a 4th customer without number, assign again → only it gets `K4`; change prefix to `M` now → 400 with the message above; two concurrent `AssignNumbers` calls (Task.WhenAll) → all numbers distinct, counter = customers+1; stale Version on PUT → 409; `settings.read`-only user gets 403 on PUT and POST.
- [ ] **Step 2: Run** `--filter FullyQualifiedName~AutomationSettingsTests` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat(automation): company letter, require ID setting, assign system account numbers`.

### Task 4: Customer ID number and system account number

**Files:**
- Modify: `src/CristoreServicesManagement.Contracts/Models.cs` (`CustomerInput`, `CustomerView`), `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlCustomerStore.cs`
- Test: `tests/CristoreServicesManagement.Tests/CustomerTests.cs` (add facts)

**Interfaces:**
- Consumes: `SqlAutomationStore.NextSystemAccount`, `SystemAccountRules.NormalizeIdNo/Match`.
- Produces:
  - `CustomerInput` gains trailing `string? IdNo = null`; `CustomerView` gains trailing `string? IdNo = null, string? SystemAccountNo = null` (selected in `Columns` as `c.IdNo AS IdNo, c.SystemAccountNo AS SystemAccountNo`).
  - Create: assigns `NextSystemAccount` (when a prefix exists) in the same transaction; IdNo normalized; required when `company_details.RequireIdNo=1` (`ArgumentException("ID number is required.")`); duplicate → `ArgumentException($"ID number {id} is already used by customer {account} ({name}).")` (check with `UPDLOCK, HOLDLOCK` like `EnsurePhonesFree`).
  - Update: IdNo editable with the same rules (required rule applies only when the edit changes IdNo or it is currently blank and required); SystemAccountNo never editable; `SameAsLoaded` compares IdNo treating null and "" equal.
  - Search (`Customers` where-clause) also matches `c.SystemAccountNo` and `c.IdNo`; sort key `"systemAccountNo"` → `c.SystemAccountNo`.
- [ ] **Step 1: Failing tests:** with prefix `K` set, create customer → `SystemAccountNo == "K1"`; without prefix → null; create with IdNo `" ab 123 "` → `"AB123"`; second customer with `ab123` → 400 "already used"; two customers with blank IdNo → both saved, IdNo null; `RequireIdNo=1` and blank → 400 "ID number is required."; update where Original omits IdNo and stored is null → 200; search `"k1"` finds the customer.
- [ ] **Step 2: Run** `--filter FullyQualifiedName~CustomerTests` — Expected: new facts FAIL, existing pass.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `--filter FullyQualifiedName~CustomerTests` — Expected: all PASS.
- [ ] **Step 5: Commit** `feat(customers): ID number and system account number`.

### Task 5: Account-number SMS — tokens, bulk via reminders, single send

**Files:**
- Modify: `src/CristoreServicesManagement.Domain/MessageTemplateRules.cs` (tokens), `src/CristoreServicesManagement.Domain/SmsReminderRules.cs` (`Render`), `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlBillingStore.Reminders.cs` (`ReminderCustomerSource` + select `c.SystemAccountNo`), `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlSmsReminderStore.cs` (pass values), `SqlAutomationStore.cs`, `Program.cs`
- Test: `tests/CristoreServicesManagement.Tests/AccountNumberSmsTests.cs`

**Interfaces:**
- Consumes: `ISmsApiSender.Send`, `AutomationLogSql.Write`, customer `SystemAccountNo`.
- Produces:
  - `MessageTemplateRules`: `public const string SystemAccount = "<SysAcc>", Paybill = "<Paybill>";` added to `Tokens` (no new `TblSms` identifier columns; `Values` unchanged).
  - `SmsReminderRules.Render(..., DateTime date, string? systemAccount = null, string? paybill = null)` — tokens replaced when the value is non-empty, otherwise left so `Measure` reports the unresolved placeholder (customer is skipped with that reason, existing behaviour).
  - Paybill value = `tblMpesaApiAuth` first row `Shortcode`, falling back to `HoCode`.
  - Template title constant `MessageTemplateRules.AccountNumberTitle = "ACCOUNT NUMBER"`.
  - `IAutomationStore.SendAccountNumber(int customerId, Actor actor, CancellationToken ct)` → `record AccountNumberSmsResult(bool Sent, string? Mobile, string Message, string Description)`; `POST /api/customers/{id:int}/send-account-number` (`messages.send`, rate-limited with the existing `"sms-test"` policy). Refusals (400 + `skipped` log row): customer not found (404, no log), no SystemAccountNo ("Assign system account numbers first."), `smsallowed=0` ("SMS is not allowed for this customer."), no `ACCOUNT NUMBER` template ("Create an SMS template titled ACCOUNT NUMBER."), unresolved placeholder. Gateway failure → `failed` log row, 200 with `Sent=false`. Success → `done` row with reference = template title.
  - Bulk: no new endpoint — the SMS reminders screen, with "All customers" selection and the `ACCOUNT NUMBER` template, renders `<SysAcc>`/`<Paybill>` per customer through the existing batch queue.
- [ ] **Step 1: Failing tests** (gateway stub as in `SmsReminderTests`): template `Dear <Customer Name>, pay to Paybill <Paybill> account <SysAcc>.`, Shortcode `600000`, customer `K1` → single send posts a payload containing `600000` and `K1`, log row `account-sms/done`; customer without number → 400 + `skipped` row, gateway untouched; no template → 400; reminder preview with the same template over two customers renders each customer's own `<SysAcc>`; customer without a number in that preview is flagged with the unresolved-placeholder error.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~AccountNumberSmsTests|FullyQualifiedName~SmsReminderTests|FullyQualifiedName~MessageTemplateTests"` — Expected: new FAIL, existing PASS.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the same filter — Expected: all PASS.
- [ ] **Step 5: Commit** `feat(messages): account-number SMS and <SysAcc>/<Paybill> tokens`.

### Task 6: Frontend — settings dialog, customer fields and send button, automation log screen

**Files:**
- Create: `frontend/src/app/features/settings/automation-dialog.component.ts`, `frontend/src/app/features/automation/automation-log.component.ts`, `frontend/src/app/features/automation/automation.service.ts`
- Modify: `frontend/src/app/features/settings/settings.component.ts` (new "Automation" card opening the dialog), `frontend/src/app/features/settings/settings.service.ts`, `frontend/src/app/features/customers/customer-dialog.component.ts` (ID number input; system account number read-only; "Send account number" button, shown with `messages.send` and when the customer has a number), `frontend/src/app/features/customers/customers.component.ts` (System acc. column, sortable), `frontend/src/app/features/customers/customers.service.ts`, `frontend/src/app/features/messages/template-dialog.component.ts` (token hints `<SysAcc>`, `<Paybill>`), `frontend/src/app/app.routes.ts` (`automation-log`, guard `settings.read`), `frontend/src/app/app.ts` (menu: under Settings group or top level "Automation log", grant `settings.read`), `frontend/src/app/features/home/home.component.ts` (module card in Administration).

**Interfaces:**
- Consumes the endpoints and records from Tasks 2–5 (same field names, camelCase JSON).
- Automation dialog: company letter input (disabled with note "Locked — numbers already issued" when `prefixLocked`), Require ID number checkbox, "Customers without a number: N", button "Assign system account numbers" (confirm dialog: "Give N customers numbers K{next}…?"), Save. Modal, no outside-click close, scroll inside dialog (UI rules).
- Log screen: from/to dates (default today EAT), kind dropdown (All, Numbers, Account SMS), search, Syncfusion grid (Time EAT, Kind, Status pill done/skipped/failed, Account, Customer, Phone, Reference, Message), server paging 15, Excel export via `StatementExcelService`; scroll inside the grid only.
- [ ] **Step 1:** Implement components and wiring.
- [ ] **Step 2: Run** strict TSC — Expected: no output (exit 0).
- [ ] **Step 3: Run** dev build — Expected: "Application bundle generation complete."
- [ ] **Step 4: Browser check** (stubbed API, Edge headless): settings → Automation dialog shows locked/unlocked states; customer dialog shows ID number and system number, send button posts to `/api/customers/{id}/send-account-number`; log screen loads, no document scroll, no console errors. Screenshot read.
- [ ] **Step 5: Commit** `feat(ui): automation settings, customer numbers, account SMS, automation log screen`.

### Task 7: Full suite, handoff document, progress

**Files:**
- Create: `docs/modules/M21-customer-numbers-automation-log-handoff.md` (what changed, migration 022, settings, how to assign numbers, how to create the `ACCOUNT NUMBER` template, bulk send through SMS reminders, checks run with results)
- Modify: `PROGRESS.md` (new "# Latest: M21 …" entry; previous Latest renamed "# Previous:")
- [ ] **Step 1: Run** the whole backend suite (no filter) — Expected: all pass (previous 212 + new), leftover test databases = 0.
- [ ] **Step 2: Write** the handoff and PROGRESS entry with the actual numbers.
- [ ] **Step 3: Commit** `docs(M21): customer numbers and automation log handoff`.

## Rulings made while planning

- Automation log and automation settings are gated by existing `settings.read` / `settings.write` instead of a new permission — a new permission would also need built-in role grants; cost if wrong: one later permission split.
- Bulk account-number SMS reuses the M19 reminders screen (customer selection + template) instead of a new bulk screen — same queue, exclusions and history; cost if wrong: a dedicated screen later.
- Paybill shown in messages comes from `tblMpesaApiAuth.Shortcode` (fallback `HoCode`); Part 2 adds `IsPaybill`/`TillNumber` and may refine it.
