# Bulk M-Pesa matching and normalized phone numbers Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Customer phone numbers are saved as 0 + 9 digits and unique across customers (normalized comparison), old numbers can be listed and converted, and M-Pesa › Payments gets a reviewed "Match several" batch.

**Architecture:** One domain normalizer (`CustomerRules.NormalizePhone` / `PhoneKey`) used by customer save, phone checks, the fix list and matching. Bulk matching reuses M24 `FindCustomer` for the proposal and the manual-match checks plus `PostMatch` for posting, one transaction per payment.

**Tech Stack:** .NET 10 minimal API, Dapper, SQL Server 2014; Angular 22 zoneless signals, Tailwind 4; xUnit internal SQL tests.

**Spec:** `docs/superpowers/specs/2026-12-26-bulk-mpesa-matching-design.md`

## Global Constraints

- Saved customer numbers: 10 digits starting with 0 (07…, 01…, 02… etc.). `+254`/`254` + 9 digits and bare 9 digits starting 7 or 1 become `0` + 9 digits; spaces and dashes are removed. Anything else is refused with: `"{Tel number|Second tel number} must be 10 digits starting with 0, for example 0712345678."`
- A number belongs to one customer; tel and second tel must differ. Comparison uses `PhoneKey` (normalized), so `254712345678` = `0712345678`.
- An old number submitted unchanged on edit is kept as stored (no format or uniqueness error for it).
- No migration and no data rewrite except the admin action **Convert to 07 form**. Live DBs (universal, KijaniWaste): SELECT only during development.
- Bulk matching: current year only; at most 200 payments per post; each payment in its own transaction; a failure skips that payment only; at most one receipt SMS per payment.
- Permissions: bulk matching = same as manual match (`mpesa.read`, `billing.read`, `billing.payments`). Fix list = `customers.write`; Convert = `admin`.
- UI rules: modal dialogs, no outside-click dismissal, no page scroll (table scrolls inside the dialog).
- Times in EAT; business dates via the existing clock/`Today`.
- Commit locally only; never commit `appsettings.Development.json`.

## Review Focus

1. A payment matched by hand (or by the auto-matcher) between preview and post → skipped "already matched", nothing posted twice. (Task 5 test `PostSkipsPaymentsMatchedSincePreview`.)
2. Two payments from the same customer in one run, first-unpaid mode → two consecutive months, not both to the same month. (Task 5 `FirstUnpaidModeSpreadsTwoPaymentsOverTwoMonths`.)
3. A customer's number changed between preview and post so the payment now has 0 or 2 customers → skipped with the reason. (Task 5 `PostRechecksTheCustomer`.)
4. Convert to 07 form where the 07 form already belongs to another customer (unique index on contact1) → that customer skipped and reported, no SQL error, others converted. (Task 3 `ConvertSkipsNumbersWhose07FormIsTaken`.)
5. Editing a customer whose stored number is legacy (`254…` or 8 digits) without touching it → saves. (Task 2 `EditKeepsUnchangedLegacyNumber`.)

---

### Task 1: Phone normalizer in the domain

**Files:**
- Modify: `src/CristoreServicesManagement.Domain/CustomerRules.cs`
- Test: `tests/CristoreServicesManagement.Tests/RulesTests.cs`

**Interfaces:**
- Produces:
  - `public static string? PhoneKey(string? value)` — lenient: normalized `0XXXXXXXXX` or null when it cannot be read as a 10-digit 0 number.
  - `public static string NormalizePhone(string? value, string field, string? existing = null)` — empty → `""`; equal (trimmed, ordinal) to `existing` → `existing.Trim()` unchanged; else `PhoneKey` or `ArgumentException` (Global Constraints wording).
  - `Normalize(...)` gains optional `string? existingContact1 = null, string? existingContact2 = null` and uses `NormalizePhone` for both numbers (tel still required). The 10-character `Limit` applies after normalizing.
  - `Phones(contact1, contact2)` compares by `PhoneKey ?? value`.

- [ ] **Step 1: Write the failing tests** (`[Theory]` in RulesTests)
  - `PhoneKey`: `"+254712345678"`, `"254712345678"`, `"712345678"`, `"0712 345 678"`, `"0712-345-678"`, `"0112345678"` → `"0712345678"`/`"0112345678"`; `"0201234567"` → itself; `"12345"`, `"07123456789"`, `"abc"`, `""`, `null` → null.
  - `NormalizePhone("254712345678","Tel number")` == `"0712345678"`; `NormalizePhone("12345","Second tel number")` throws with message `"Second tel number must be 10 digits starting with 0, for example 0712345678."`; `NormalizePhone("12345","Tel number","12345")` == `"12345"`; `NormalizePhone("","Second tel number")` == `""`.
  - `Phones("0712345678","254712345678")` throws `"Second tel number must differ from the tel number."`.
- [ ] **Step 2: Run** `bash $S/t.sh "FullyQualifiedName~RulesTests"` — Expected: FAIL (methods missing).
- [ ] **Step 3: Implement** in `CustomerRules.cs` (`PhoneKey` mirrors `PaymentIntakeRules.RealPhone` but accepts any 0 + 9 digits; `RealPhone` stays as is).
- [ ] **Step 4: Run** the same filter — Expected: PASS.
- [ ] **Step 5: Commit** `feat(customers): normalize phone numbers to 0 + 9 digits`

### Task 2: Customer save and phone check use normalized numbers

**Files:**
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlCustomerStore.cs` (Create ~L95–125, Update ~L172–205, `PhoneOwnerOf`, `PhoneInUse`, `EnsurePhonesFree` ~L268–294)
- Test: `tests/CristoreServicesManagement.Tests/CustomerTests.cs`

**Interfaces:**
- Consumes: Task 1.
- Produces: `PhoneOwnerOf` finds owners by key: SQL prefilter `RIGHT(LTRIM(RTRIM(contact1)),9)=@last9 OR RIGHT(LTRIM(RTRIM(contact2)),9)=@last9` (locked variant keeps `UPDLOCK, HOLDLOCK`), then C# filter `PhoneKey(Contact1|Contact2) == key`. Keys that are null (legacy unreadable) fall back to exact trimmed comparison. `PhoneInUse` normalizes its input with `PhoneKey` (400 if null).
- Update: pass `before.Contact1/Contact2` as `existingContact1/2`; "changed" = numbers whose key differs from the keys of the stored numbers.

- [ ] **Step 1: Write failing tests** (API level, `M12.SignIn` + existing customer create/update helpers in CustomerTests):
  - `CreateSavesNumbersIn07Form`: create with tel `+254712000001`, second `254112000002` → row has `0712000001`, `0112000002`.
  - `CreateRefusesANumberStoredByAnotherCustomerIn254Form`: seed customer row directly with `contact1='254712000003'`; create with `0712000003` → 400 mentioning `already used by customer`.
  - `CreateRefusesBadFormat`: tel `12345` → 400 with the Global Constraints message.
  - `EditKeepsUnchangedLegacyNumber`: seed `contact1='12345678'`; edit only the name → 200, contact1 still `12345678`.
  - `EditNormalizesAChangedNumber`: change tel to `254712000004` → stored `0712000004`.
  - `PhoneCheckFinds254FormOwner`: `GET /api/customers/phone-check?number=0712000003` → `inUse: true`.
- [ ] **Step 2: Run** `bash $S/t.sh "FullyQualifiedName~CustomerTests"` — Expected: the 6 new tests FAIL.
- [ ] **Step 3: Implement** as in Interfaces.
- [ ] **Step 4: Run** the same filter — Expected: PASS (all CustomerTests).
- [ ] **Step 5: Commit** `feat(customers): save and check phone numbers in 07 form`

### Task 3: Phone numbers to fix — list and Convert to 07 form

**Files:**
- Create: `src/CristoreServicesManagement.Contracts/PhoneIssues.cs`
- Modify: `src/CristoreServicesManagement.Application/IApplicationStore.cs` (`ICustomerStore`), `SqlCustomerStore.cs` (new partial file `SqlCustomerStore.PhoneIssues.cs`), `src/CristoreServicesManagement.Api/Program.cs`
- Test: create `tests/CristoreServicesManagement.Tests/PhoneIssueTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record PhoneIssue(string Number, string Kind, IReadOnlyList<PhoneIssueCustomer> Customers);` Kind ∈ `"shared"`, `"same-twice"`, `"format"`.
  - `public sealed record PhoneIssueCustomer(int Id, string Account, string Name, string? Contact1, string? Contact2);`
  - `public sealed record PhoneConvertResult(int Converted, IReadOnlyList<PhoneConvertSkip> Skipped);` `PhoneConvertSkip(int Id, string Account, string Number, string Reason)`.
  - `Task<IReadOnlyList<PhoneIssue>> PhoneIssues(CancellationToken ct)`; `Task<PhoneConvertResult> ConvertPhones(Actor actor, CancellationToken ct)`.
  - `GET /api/customers/phone-issues` (`customers.write`); `POST /api/customers/phone-issues/convert` (`admin`).
- Rules: grouping by `PhoneKey ?? trimmed` in C# over all customers' numbers (≈2k rows; fine). `format` = stored trimmed ≠ its `PhoneKey` (includes null key). Convert: for each number whose key is non-null and ≠ stored, set it to the key only if no other customer owns the key and it would not equal the customer's other number; otherwise skip with `"0712345678 is used by customer K12 (NAME)"` or `"Same as the other number"`. One transaction per customer; audit `CustomerPhoneConverted` with before/after.

- [ ] **Step 1: Write failing tests**: `ListsSharedSameTwiceAndFormatIssues` (seed three cases, assert kinds and accounts); `ConvertChanges254NumbersTo07Form`; `ConvertSkipsNumbersWhose07FormIsTaken` (seed `0712000010` on A and `254712000010` on B → B skipped with reason, A untouched, no 500); `ConvertNeedsAdmin` (ordinary user → 403).
- [ ] **Step 2: Run** `bash $S/t.sh "FullyQualifiedName~PhoneIssueTests"` — Expected: FAIL (404 / missing types).
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat(customers): phone numbers to fix list and convert to 07 form`

### Task 4: Customers UI — normalize, warn, fix list

**Files:**
- Modify: `frontend/src/app/features/customers/customer-dialog.component.ts`, `customers.component.ts`, `customers.service.ts`, `frontend/src/app/api.ts`
- Create: `frontend/src/app/features/customers/phone-issues-dialog.component.ts`

**Interfaces:**
- Consumes: Task 3 endpoints, existing `phone-check`.
- Produces: `CustomersService.phoneIssues(): Promise<PhoneIssue[]>`, `convertPhones(): Promise<PhoneConvertResult>`.
- Customer dialog: on blur, a tel field showing a 254/+254/9-digit value is rewritten to its 07 form (same JS rule as `PhoneKey`). On opening an existing customer, call `phone-check` with `exceptId` for each stored number; if in use show an amber note `"This number is also on customer K12 (NAME). Fix one of them."` (save still allowed).
- Customers screen: button **Phone numbers to fix** (visible with `customers.write`) opens the dialog: table Number · Problem (Shared / Entered twice / Not in 07 form) · Customers (account · name, each opens the edit dialog). Admin sees **Convert to 07 form** with a confirm, then shows "Converted N · Skipped M" and the skip reasons.

- [ ] **Step 1:** Build: `npx ng build --configuration development` (from frontend/) — Expected: success.
- [ ] **Step 2:** Headless QA with stubbed API (`QA=… node $S/run-qa2.cjs`): blur `+254712345678` → `0712345678`; warning shown when phone-check says in use; fix dialog lists 3 kinds; Convert shows result; no page scroll; no console errors.
- [ ] **Step 3: Commit** `feat(customers): phone fix list and 07 form in the customer dialog`

### Task 5: Bulk matching backend

**Files:**
- Create: `src/CristoreServicesManagement.Contracts/BulkMatch.cs`, `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlBillingStore.BulkMatch.cs`
- Modify: `IApplicationStore.cs` (`IBillingStore`), `Program.cs`, `SqlBillingStore.AutoMatch.cs` (`FindCustomer` phone lookup uses `CustomerRules.PhoneKey` so stored `254…` numbers match)
- Test: create `tests/CristoreServicesManagement.Tests/BulkMatchTests.cs`

**Interfaces:**
- Consumes: `SqlBillingStore.FindCustomer(c, tx, PendingMatch, ct)`, `PostMatch(...)`, `BillingLock.Take`, `AutoMatchRules.FirstOpenMonth/PostingDate`, `ReceiptQueue.Wake()`, `AutomationLogSql.Write`.
- Produces:
  - `public sealed record BulkMatchQuery(DateTime? From, DateTime? To, string? Search, int? Month);` (Month null = first unpaid month)
  - `public sealed record BulkMatchRow(int Id, string TransactionNumber, DateTime? EntryDate, string? Payer, string? Tel, decimal? Amount, bool FromApi, string? Account, string? CustomerName, int Year, int? Month, bool Ready, string Reason, int MatchRevision);` Reason when Ready: `"by system account number" | "by ID number" | "by phone" | "by M-Pesa name"`; else `"No match"`, `"2 candidates"`, `"No 2026 billing"`, `"No unpaid billed month in 2026"`, `"The payment has no amount"`.
  - `public sealed record BulkMatchItem(int Id, string Account, int? Month, string ExpectedTransactionNumber, decimal ExpectedAmount, int ExpectedMatchRevision);`
  - `public sealed record BulkMatchRequest(IReadOnlyList<BulkMatchItem> Items);`
  - `public sealed record BulkMatchResult(int Matched, IReadOnlyList<BulkMatchSkip> Skipped);` `BulkMatchSkip(int Id, string TransactionNumber, string Reason)`.
  - `Task<IReadOnlyList<BulkMatchRow>> BulkMatchPreview(BulkMatchQuery q, CancellationToken ct)` — unmatched rows in range (same filter as `IMpesaStore.Payments` unmatched), max 200, read-only transaction. API rows use the tenant `IsPaybill` rule; SMS rows use the Buy Goods rule (name, then phone).
  - `Task<BulkMatchResult> BulkMatch(BulkMatchRequest r, Actor actor, CancellationToken ct)` — 0 or >200 items → `ArgumentException`. Per item, own transaction: billing lock; manual-match checks (status, amount, trx, revision, live link) → skip reason `"Already matched"` / `"Changed since preview"`; rerun `FindCustomer` → must be exactly `Account` else skip `"The customer match changed; match it by hand"`; month = `Month` or `FirstOpenMonth` at that moment; `PostMatch(..., PostingDate(transaction_date, today), today.Year, month, actor, automatic: false)`; audit `MpesaPaymentMatched` with `bulk = true`; automation log kind `match`, status `done`, message `"Matched to {account} {name} for {Month} {year} by {user} (bulk)"`. `ArgumentException`/`ConcurrencyConflictException` → rollback, skip with its message.
  - `POST /api/mpesa/payments/bulk-match/preview` and `POST /api/mpesa/payments/bulk-match`, both `RequireAuthorization("mpesa.read", "billing.read", "billing.payments")`; the second calls `receipts.Wake()` when `Matched > 0`.

- [ ] **Step 1: Write failing tests** (seed with `M13.Estate/Customer/Row` and direct `mpesa_details` inserts as in `MpesaMatchingTests`; auto matching off):
  - `PreviewProposesOnlySingleCustomerMatches`: one by phone (`254…` stored tel), one shared phone → `Ready=false, Reason="2 candidates"`, one unknown → `"No match"`.
  - `PostMatchesTickedPaymentsToFirstUnpaidMonthAndQueuesOneReceiptEach`.
  - `ChosenMonthPostsAllToThatMonth`.
  - `FirstUnpaidModeSpreadsTwoPaymentsOverTwoMonths`.
  - `PostSkipsPaymentsMatchedSincePreview` (match one via the single endpoint between preview and post → skipped `"Already matched"`, one payment row only).
  - `PostRechecksTheCustomer` (give a second customer the same tel after preview → skipped).
  - `MoreThan200ItemsIsRefused` → 400.
  - `BulkMatchNeedsBillingPaymentsPermission` → 403 for a user without it.
- [ ] **Step 2: Run** `bash $S/t.sh "FullyQualifiedName~BulkMatchTests"` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `bash $S/t.sh "FullyQualifiedName~BulkMatchTests|FullyQualifiedName~AutoMatchTests|FullyQualifiedName~MpesaMatchingTests"` — Expected: PASS.
- [ ] **Step 5: Commit** `feat(mpesa): bulk match preview and post`

### Task 6: Match several dialog

**Files:**
- Create: `frontend/src/app/features/mpesa/mpesa-bulk-match-dialog.component.ts`
- Modify: `mpesa-payments.component.ts` (button **Match several** next to Refresh, shown when `canMatch()`), `mpesa.service.ts`, `frontend/src/app/api.ts`

**Interfaces:**
- Consumes: Task 5 endpoints/types. `MpesaService.bulkPreview(q: BulkMatchQuery)`, `bulkMatch(r: BulkMatchRequest)`.
- Dialog (wide): Month select `First unpaid month` (default) or January…December → **Find matches** (uses the screen's from/to/search) → table Received · Trx · Payer · Amount · Customer · Month · Status; ready rows ticked, others greyed with reason; header tick-all for ready rows; footer "{n} ticked · KES total". **Post ticked** (confirm `"Post {n} M-Pesa payments to billing?"`) → result "Matched X · Skipped Y" with the skip list; closing reloads the payments list. Busy states `Finding…`/`Posting…`; table scrolls inside the dialog.

- [ ] **Step 1:** `npx ng build --configuration development` — Expected: success.
- [ ] **Step 2:** Headless QA (stubbed API, 1280×720 and 910×512): button visible only with permissions; preview rows ticked/greyed correctly; POST body has only ticked items with `month: null` in first-unpaid mode; result shown; no page scroll; no console errors.
- [ ] **Step 3: Commit** `feat(mpesa): Match several dialog`

### Task 7: Docs and full verification

**Files:**
- Create: `docs/modules/M28-bulk-matching-phone-numbers-handoff.md` (what it does, owner test checklist, deploy notes: no migration)
- Modify: `PROGRESS.md` (new "Latest" entry; previous renamed "Previous")

- [ ] **Step 1:** Full suite `bash $S/t.sh ""` — Expected: all pass; then drop leftover internal test databases (leftover = 0).
- [ ] **Step 2: Commit** `docs: M28 bulk matching and phone numbers handoff`
