# Excel Import (Estates and Customers) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** New-company onboarding: download an .xlsx template for estates and for customers, upload it, see every row problem, and save the whole file in one transaction only when it has no errors.

**Architecture:** A new `SqlImportStore` (ClosedXML) reads and writes the workbooks. Check and save share one path: one transaction, one savepoint per row, each row run through the existing create code (`SqlApplicationStore.CreateEstate` / `SqlCustomerStore.Create`, refactored to accept an open connection and transaction). Check always rolls back; save commits only with zero errors. Six endpoints; one import dialog component reused by the Estates and Customers screens.

**Tech Stack:** .NET 10 minimal API, Dapper, ClosedXML, SQL Server 2014, Angular 22 (zoneless signals), Tailwind 4, xUnit internal SQL tests.

**Spec:** docs/superpowers/specs/2026-12-29-excel-import-design.md

## Global Constraints

- Only .xlsx; max 5 MB file (base64 content in JSON `{ fileName, content }`); max 5,000 data rows per sheet.
- Create only: an estate code or name that already exists, or a duplicate inside the file, is a row error.
- Save is all or nothing; check never leaves anything behind (account numbers, house codes, system account numbers untouched).
- Every customer row goes through `SqlCustomerStore` create logic — no second set of customer rules.
- Status is always Active. "Invoice" in Type means Credit.
- Permissions: estates import = `estates.write`; customers import = `customers.write`. Tenant database only.
- UI: modal, no outside-click dismissal, no page scroll (errors scroll inside the dialog), busy state on Check/Save.
- No migration.

## Review Focus

- Tel typed as a number in Excel (leading 0 lost, e.g. 712345678) → accepted and rewritten to 0712345678 like the form (phoneKey), not "invalid".
- Dates stored as Excel serial numbers vs text "2026-12-01" → both read; a garbage date is a row error naming the column.
- Same tel twice in the file → second row gets the "already used by customer …" error (savepoint keeps row 1's insert).
- Header with different case/extra spaces or columns reordered → still matched; a missing required header → one row-1 error, no row processing.
- Blank trailing rows formatted by Excel → skipped, not reported as errors.

---

### Task 1: Create logic on an open transaction

**Files:**
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlApplicationStore.cs` (CreateEstate ~line 99)
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlCustomerStore.cs` (Create ~line 94)

**Interfaces:**
- Produces: `internal async Task<EstateView> CreateEstateIn(SqlConnection c, DbTransaction tx, EstateInput input, Actor actor, CancellationToken ct)` on SqlApplicationStore; `internal async Task<CustomerView> CreateIn(SqlConnection c, DbTransaction tx, CustomerInput input, Actor actor, CancellationToken ct)` on SqlCustomerStore. Public `CreateEstate` / `Create` open the connection + transaction, call the `In` method, commit.

- [ ] **Step 1:** Refactor both (pure move, no behaviour change).
- [ ] **Step 2:** Run `bash $S/t.sh "FullyQualifiedName~EstateTests|FullyQualifiedName~CustomerTests|FullyQualifiedName~FirstPaymentYear|FullyQualifiedName~PickupDay"`. Expected: all pass (refactor covered by existing tests).
- [ ] **Step 3:** Commit `refactor: estate and customer create on an open transaction`.

### Task 2: Estates import (server)

**Files:**
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/CristoreServicesManagement.Infrastructure.SqlServer.csproj` (add `ClosedXML`, latest stable)
- Create: `src/CristoreServicesManagement.Contracts/Imports.cs`
- Create: `src/CristoreServicesManagement.Application/IImportStore.cs`
- Create: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlImportStore.cs` (shared: decode/size checks, sheet reading, header map, cell readers, savepoint loop)
- Create: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlImportStore.Estates.cs`
- Modify: `src/CristoreServicesManagement.Api/Program.cs` (DI + 3 endpoints)
- Test: `tests/CristoreServicesManagement.Tests/ImportTests.cs`

**Interfaces:**
- Produces (Contracts): `record ImportFile(string FileName, string Content)`; `record ImportError(int Row, string Column, string Message)`; `record ImportResult(int Rows, IReadOnlyList<ImportError> Errors, int Saved)`.
- Produces (Application): `interface IImportStore { Task<byte[]> EstatesTemplate(CancellationToken ct); Task<ImportResult> Estates(ImportFile file, bool save, Actor actor, CancellationToken ct); Task<byte[]> CustomersTemplate(CancellationToken ct); Task<ImportResult> Customers(ImportFile file, bool save, Actor actor, CancellationToken ct); }`
- Produces (store internals used by Task 3): `RunRows(SqlConnection c, SqlTransaction tx, IEnumerable<int> rows, Func<int, Task> createRow)` — per row `tx.Save("r")`; on `ArgumentException`/`ConcurrencyConflictException` `tx.Rollback("r")` and add `ImportError(row, column, message)`; header map `Dictionary<string,int>` keyed by trimmed lower-case header; cell readers `Text(row, header)`, `Number(...)`, `Date(...)` (Excel date or text yyyy-MM-dd / dd/MM/yyyy; bad value → ImportError with that column name). Column on an error raised by create logic: `""` (message already names the field).
- Endpoints: `GET /api/imports/estates/template` → File(bytes, xlsx mime, "estates-template.xlsx"); `POST /api/imports/estates/check` and `/save` with `ImportFile` → `ImportResult`. All `.RequireAuthorization("estates.write")`.
- Bad file (not base64, >5 MB, not an .xlsx, no "Estates" sheet, >5,000 rows) → `ArgumentException` → 400 with message.
- Template: sheet "Estates", headers `Code, Name, Start no, Charges` (Code/Name text format), frozen header row.

- [ ] **Step 1: Write failing tests** in ImportTests.cs (`[Collection("Internal tenant SQL")]`, admin via TenantApiHost; workbook built in the test with ClosedXML; unique codes per test via random 4-char suffix):
  - `EstatesTemplateHasHeaders`: GET template → 200, sheet "Estates" row 1 = `["Code","Name","Start no","Charges"]`.
  - `EstatesCheckReportsRowsAndSavesNothing`: rows (2) valid, (3) charges 0, (4) code repeated from row 2 → check returns `Rows=3`, errors exactly rows 3 and 4 (row 4 message contains "already"), `Saved=0`; DB has none of the codes.
  - `EstatesSaveAllOrNothing`: save of the same file → `Saved=0`, none in DB; save of a file with only valid rows (2 rows, blank Start no → 1, trailing blank row) → `Saved=2`, both in DB with start_no 1.
  - `EstatesImportNeedsEstatesWrite`: user without estates.write → 403 on check.
  - `BadFileIs400`: content "not base64" and a valid xlsx without an Estates sheet → 400.
- [ ] **Step 2:** Run `bash $S/t.sh "FullyQualifiedName~ImportTests"`. Expected: compile error (ImportFile/IImportStore missing).
- [ ] **Step 3:** Implement contracts, interface, SqlImportStore (+Estates), DI (`new SqlImportStore(connections, clock)`; it constructs `SqlApplicationStore`/`SqlCustomerStore` with the same factory and clock to reach the `In` methods), endpoints.
- [ ] **Step 4:** Run the tests. Expected: 5 pass.
- [ ] **Step 5:** Commit `feat(import): estates Excel template, check and save`.

### Task 3: Customers import (server)

**Files:**
- Create: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlImportStore.Customers.cs`
- Modify: `src/CristoreServicesManagement.Api/Program.cs` (3 endpoints, `customers.write`)
- Test: `tests/CristoreServicesManagement.Tests/ImportTests.cs`

**Interfaces:**
- Consumes: Task 1 `CreateIn`, Task 2 `RunRows`, cell readers, `ImportResult`.
- Headers (exact text): `Name, M-Pesa name, Tel, Second tel, ID number, Type, Estate, House no., Road, Payment period, Charges, Account date, First payment month, First payment year, Opening balance, Last pay date, SMS allowed, WhatsApp allowed, Pickup day`. Required headers: Name, M-Pesa name, Tel, Type, Estate.
- Row → `CustomerInput` mapping (defaults from the spec table): Type Cash/Credit/Invoice→Credit (else error "Type must be Cash or Credit."); Estate matched case-insensitively against `dbo.estate` code then name, loaded once inside the transaction (unknown → "Estate … not found. Import estates first."); Payment period label→1/3/6/12, blank 1; Charges blank → estate charges; Account date blank → business today; First payment month blank → `CustomerRules.DefaultFirstPaymentMonth(accountDate, CurrentMonthAsStart)`; Last pay date blank → account date; SMS blank Yes, WhatsApp blank No (Yes/No/True/False/1/0); Status "Active"; numeric Tel/ID cells formatted without decimals (a tel number cell 712345678 becomes "712345678", then create's phone rule adds the 0).
- Template: sheet "Customers" (headers above; Tel, Second tel, ID number columns text-formatted), sheet "Instructions" (one line per column: required/default/allowed values from the spec table), hidden sheet "Lists" with Types, Periods, Months, Pickup days and the company's current estate codes; data-validation drop-downs on Type, Estate, Payment period, First payment month, Pickup day for rows 2–5001.

- [ ] **Step 1: Write failing tests** (each test creates its own estate via `M13.Estate`, refers to it by code; random tels via `"07" + 8 digits`):
  - `CustomersTemplateHasHeadersAndEstateList`: headers exactly as above; "Lists" sheet contains the test estate code.
  - `CustomersCheckFindsRowErrors`: rows: valid Cash; unknown estate; Type "Monthly"; tel duplicated from row 2; bad Account date "31/31/2026" → errors on rows 3,4,5,6 with columns "Estate","Type","","Account date"; `Saved=0`; no customer with those tels in DB.
  - `CustomersSaveLikeNewCustomer`: valid rows — (a) Cash, blank charges, tel as number 712345678, Opening balance 500, Pickup day "monday"; (b) Type "Invoice" → saved Credit; → `Saved=2`; (a) has contact1 "07…", charges = estate charges, PickupDay "Monday", a `OB/<account>` statement of 500, and a balance row for the business year; (b) category "Credit", no balance row.
  - `CustomersImportNeedsCustomersWrite`: user without customers.write → 403.
  - `MissingRequiredHeaderIsOneError`: no "Tel" column → exactly one error, Row 1, Column "Tel".
- [ ] **Step 2:** Run `bash $S/t.sh "FullyQualifiedName~ImportTests"`. Expected: new tests fail (404 on endpoints).
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run. Expected: all ImportTests pass.
- [ ] **Step 5:** Commit `feat(import): customers Excel template, check and save`.

### Task 4: Import dialog on Estates and Customers

**Files:**
- Create: `frontend/src/app/shared/import-dialog.component.ts`
- Create: `frontend/src/app/features/imports/imports.service.ts`
- Modify: `frontend/src/app/api.ts` (ImportFile, ImportError, ImportResult types)
- Modify: `frontend/src/app/features/estates/estates.component.ts`, `frontend/src/app/features/customers/customers.component.ts`

**Interfaces:**
- `ImportsService`: `template(kind: 'estates' | 'customers'): Promise<Blob>` (api.download), `check(kind, file: ImportFile)`, `save(kind, file)` → `ImportResult`.
- `ImportDialogComponent` inputs `open`, `kind`, `title`; outputs `closed`, `saved(count)`. Steps: **Download template** button (saves blob as `<kind>-template.xlsx`); file input accept `.xlsx` (reject >5 MB client-side with the server's message text); **Check file** → shows "N rows checked" and an error table (Row, Column, Problem) scrolling inside the dialog, or "No problems found"; **Save N rows** enabled only after a check with zero errors and an unchanged file; Close. Busy labels "Checking…" / "Saving…"; buttons disabled while busy. Uses the shared `app-dialog` (no outside-click close).
- Screens: Estates header button **Import from Excel** (canWrite), Customers header button **Import from Excel** (canWrite), both reload their list on `saved` and show "N estates imported." / "N customers imported." through DialogService.showMessage.

- [ ] **Step 1:** Implement; `npx tsc -p tsconfig.app.json --noEmit` and `npx ng build --configuration development`. Expected: both clean.
- [ ] **Step 2:** Browser check (local Edge via playwright, stubbed `/api/**`): open dialog from Customers, check returns 2 errors → table shows them and Save disabled; check returns 0 errors → Save enabled → saved message; no document scroll at 1366×768; screenshot read.
- [ ] **Step 3:** Commit `feat(import): Excel import dialog on Estates and Customers`.

### Task 5: Record and verify

- [ ] **Step 1:** PROGRESS.md: new "Latest: M34 Excel import…" entry (what, endpoints, limits, no migration, verification); demote M33 to Previous.
- [ ] **Step 2:** Full backend suite `bash $S/t.sh "FullyQualifiedName~CristoreServicesManagement"`; expected all pass, leftover=0.
- [ ] **Step 3:** Commit `docs: M34 Excel import`.
