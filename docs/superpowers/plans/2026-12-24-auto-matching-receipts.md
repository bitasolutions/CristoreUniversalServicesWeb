# Auto-matching and receipts Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** API-received M-Pesa payments that belong to exactly one customer are posted to that customer's first unpaid month of the current year, and customers get an SMS receipt (automatic and manual matches), all logged.

**Architecture:** Migration 024 adds the setting, an inbox `matchstate` marker and a receipt queue. The M22 inbox worker, after storing payments, runs `IAutoMatchStore.MatchPending` in the same tenant scope; matching reuses the M14 match path in `SqlBillingStore`. Receipts are queued in the match transaction and sent by a new background dispatcher through `SmsApiSender`.

**Tech Stack:** .NET 10 minimal API, Dapper, SQL Server 2014, xUnit internal SQL tests, Angular 22 signals.

**Spec:** `docs/superpowers/specs/2026-12-24-auto-matching-receipts-design.md`

## Global Constraints

- Additive guarded migration `database/universal/024_auto_matching_receipts.sql`; never edit 001–023; SQL Server 2014 (no STRING_AGG, no CREATE OR ALTER).
- Desktop tables (`company_details`, `mpesa_details`, `customer`) changed only when `OBJECT_ID(...) IS NOT NULL AND COL_LENGTH(...) IS NULL`.
- Automatic posts: regular payment username `auto`, no `app.AuditEvents` row (ActorId must be a real user), automation log ActorId NULL.
- Log kinds: `match`, `receipt` (constants `AutomationKinds.Match`, `AutomationKinds.Receipt`). Status done / skipped / failed.
- Templates: `PAYMENT RECEIPT` (existing `MessageTemplateRules.PaymentReceiptTitle`), new `PAYMENT RECEIVED`; new token `<Code>`.
- SMS via configured SMS API only (`UseSmsGatewayApp=1` → skipped); never log or print keys.
- Times EAT via `BusinessTime`; tests use tenant-a/tenant-b isolated databases; UI: no page scroll.

## Review Focus

1. A manual match racing an automatic match of the same payment → only one posts; the other is refused/skipped, one receipt.
2. Auto matching switched off while payments are `pending` → those rows are not posted (state set `off`-skipped at match time).
3. BillRef typed with lower case/spaces (`k 12`) matches K12; a BillRef equal to one customer's ID and another's system number → the system number step wins.
4. Payment dated last year (pull catching up after New Year) → posted with today's date in the current year, not refused.
5. SMS API down while sending receipts → row failed and logged, the payment stays posted, other receipts continue.

---

### Task 1: Migration 024 and the setting

**Files:**
- Create: `database/universal/024_auto_matching_receipts.sql`
- Modify: `src/CristoreServicesManagement.Contracts/PaymentLinks.cs`, `src/CristoreServicesManagement.Contracts/Automation.cs`, `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlPaymentIntakeStore.Settings.cs`
- Test: `tests/CristoreServicesManagement.Tests/AutoMatchTests.cs` (new), migration probe in `SystemAccountTests.cs` style

**Interfaces:**
- Produces: `PaymentLinkSettingsView(..., bool AutoMatch, string Version)` and `PaymentLinkSettingsUpdate(..., bool AutoMatch)` (AutoMatch appended last before Version / last); `AutomationKinds.Match = "match"`, `AutomationKinds.Receipt = "receipt"`; columns `company_details.AutoMatch`, `payment_inbox.matchstate varchar(10)`, `payment_inbox.matchedutc datetime2`, table `dbo.payment_receipt_queue(id int IDENTITY PK, mpesaid int NOT NULL UNIQUE, account varchar(45) NULL, phone varchar(15) NULL, message nvarchar(320) NOT NULL, kind varchar(10), status varchar(10) DEFAULT 'pending', createdutc, sentutc NULL, error nvarchar(400) NULL)`; filtered index on `payment_inbox(matchstate) WHERE matchstate='pending'`, index on queue `(status) WHERE status='pending'`; GRANT SELECT, INSERT, UPDATE on the queue as 023 grants.

- [ ] **Step 1: Failing tests** `MigrationAddsAutoMatchObjects` (COL_LENGTH of the three columns not null, OBJECT_ID of the queue not null) and `AutoMatchSettingRoundTrips` (GET `/api/settings/payment-links` → `AutoMatch == false`; PUT with `AutoMatch = true` → GET true; Version changes).
- [ ] **Step 2: Run** `t.sh "AutoMatchTests"` → FAIL (column missing / compile error).
- [ ] **Step 3: Implement** the migration, contract fields, settings read/write of `company_details.AutoMatch` (included in Version and the settings audit before/after).
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(auto-match): migration 024 and Enable auto matching setting`.

### Task 2: Matching engine

**Files:**
- Create: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlBillingStore.AutoMatch.cs`, `src/CristoreServicesManagement.Domain/AutoMatchRules.cs`
- Modify: `SqlBillingStore.Mpesa.cs` (extract shared post), `SqlPaymentIntakeStore.Processing.cs` (set matchstate), `src/CristoreServicesManagement.Application/IApplicationStore.cs`, `src/CristoreServicesManagement.Api/Payments/PaymentInboxQueue.cs`, `Program.cs` (DI)
- Test: `tests/CristoreServicesManagement.Tests/AutoMatchTests.cs`

**Interfaces:**
- Consumes: Task 1 columns; `PaymentInboxQueue.DrainTenant`.
- Produces:
  - `public interface IAutoMatchStore { Task<int> MatchPending(int max, CancellationToken ct); }` (Application), implemented by `SqlBillingStore`.
  - `AutoMatchRules.FirstOpenMonth(int startingMonth, IReadOnlyList<decimal> months) -> int?` (first m ≥ startingMonth with months[m-1] ≤ 0).
  - `AutoMatchRules.PostingDate(string? transactionDate, DateTime todayEat) -> DateTime` (parsed yyyy-MM-dd if same year and ≤ today, else today).
  - `private async Task<RegularPaymentView> PostMatch(SqlConnection c, DbTransaction tx, int mpesaId, string account, DateTime date, int year, int month, Actor? actor, CancellationToken ct)` used by `MatchMpesa` (actor set, audit written) and auto (actor null → username `auto`, no audit). `StoreSql.Username` / `ReceivePaymentInTransaction` take the username override.
  - `internal static Task EnqueueReceipt(SqlConnection c, DbTransaction tx, int mpesaId, RegularPaymentView payment, CancellationToken ct)` — stub that does nothing in this task; Task 3 fills it.
- Processing: on Outcome.Stored, `UPDATE payment_inbox SET matchstate = CASE WHEN company AutoMatch=1 THEN 'pending' ELSE 'off' END`.
- `DrainTenant` returns `ProcessPending(...) + MatchPending(Batch)` (match runs even when nothing new was stored).
- MatchPending per row: own transaction, `BillingLock.Take`, re-read row with UPDLOCK where `matchstate='pending'`; if AutoMatch now off → `skipped` "Auto matching is off"; mpesa_details status already 1 → `skipped` "Already matched"; else candidates → month → PostMatch; ArgumentException/ConcurrencyConflictException → `skipped` with message; always one `match` log line and `matchedutc`.
- Candidate SQL per spec: Paybill steps SystemAccountNo / IdNo (normalised `SystemAccountRules.NormalizeIdNo` for BillRef) / phone; Buy Goods name OR phone; phones compared as `254…` (normalise customer contact1/contact2 in C# after fetching rows LIKE the last 9 digits).
- Log message copy: `Matched to {account} {name} for {Month} {year} by {system account number|ID number|phone|M-Pesa name|phone}`; `No match`; `{n} candidates`; `No {year} billing`; `No unpaid billed month in {year}`.

- [ ] **Step 1: Failing tests** in `AutoMatchTests` (clock 2031-03-15 09:00 EAT, Paybill link, AutoMatch on, customer K-numbered with 2031 balance row, January paid):
  - `PaybillMatchesBySystemAccountNumber`: C2b bill `"k 12"`-style lower-case system number → payment posted for February 2031, mpesa status 1, `mpesa_billing_payment` row, username `auto`, log `match` done text contains "by system account number".
  - `PaybillFallsBackToIdThenPhone`: bill = customer IdNo → "by ID number"; bill unknown + msisdn = contact1 in 07 form → "by phone".
  - `SystemNumberStepWinsOverId` (Review Focus 3).
  - `SeveralCandidatesAreLeft`: two customers with same phone → no post, log skipped "2 candidates".
  - `BuyGoodsUsesNameAndPhone`: IsPaybill 0, saved mpesaname equal → posted "by M-Pesa name".
  - `NoOpenMonthIsLeft`: all months paid → skipped "No unpaid billed month in 2031"; no balance row → "No 2031 billing".
  - `OffMeansNotMatched`: AutoMatch off → matchstate `off`, nothing posted; switching on later does not post it; pending then switched off → skipped "Auto matching is off" (Review Focus 2).
  - `LastYearPaymentPostsToday` (Review Focus 4): transaction date 2030-12-31 → payment date 2031-03-15.
  - `ManualMatchAfterAutoIsRefused` (Review Focus 1): after auto post, MatchMpesa API → 409.
  - `SmsPaymentsAreNotMatched`: a row inserted into mpesa_details directly (FromApi 0) stays unmatched after Drain.
- [ ] **Step 2: Run** `t.sh "AutoMatchTests"` → FAIL.
- [ ] **Step 3: Implement** per Interfaces.
- [ ] **Step 4: Run** `t.sh "AutoMatchTests|MpesaTests|PaymentInbox"` → PASS.
- [ ] **Step 5: Commit** `feat(auto-match): match API payments to one customer's first unpaid month`.

### Task 3: Receipts queue and sender

**Files:**
- Create: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlReceiptStore.cs`, `src/CristoreServicesManagement.Api/Messaging/ReceiptQueue.cs`
- Modify: `SqlBillingStore.AutoMatch.cs` (EnqueueReceipt, thanks), `src/CristoreServicesManagement.Domain/MessageTemplateRules.cs` (`PaymentReceivedTitle = "PAYMENT RECEIVED"`, `Code = "<Code>"` in Tokens), `SmsReminderRules.Render` (optional `code` parameter), `Program.cs`
- Test: `tests/CristoreServicesManagement.Tests/PaymentReceiptTests.cs`

**Interfaces:**
- Consumes: Task 2 `EnqueueReceipt` call sites (auto and manual), `ReminderSources(c, tx, [balanceRowId], today, ct)` for `<Bal>`.
- Produces: `public interface IReceiptStore { Task<int> SendPending(int max, CancellationToken ct); }`; `ReceiptQueue` (Wake, DrainAll, DrainTenant(Guid)) + `ReceiptDispatcher : BackgroundService` (poll 15 s), same shape as `SmsReminderQueue`; match paths call `ReceiptQueue.Wake()` via `IReceiptSignal` after commit.
- Enqueue rules (in the match transaction, only when `SendPaymentReceipt=1`): recipient Paybill → contact1; Buy Goods → mpesa tel if `KenyanMobile` succeeds, else contact1; customer smsallowed 0 → row `skipped` + log "SMS is not allowed for this customer."; no template → row `skipped` + log "Create an SMS template titled PAYMENT RECEIPT."; invalid number → `skipped` "No valid mobile number."; message rendered at enqueue (balance after payment). `INSERT ... WHERE NOT EXISTS (mpesaid)`.
- Thanks: in MatchPending, Buy Goods outcome not posted (or matchstate `off` at intake) with real mobile and template PAYMENT RECEIVED and SendPaymentReceipt=1 → kind `thanks`, `<Customer Name>` = first word of M-Pesa name. No template → nothing.
- SendPending: claim `pending` (UPDLOCK, READPAST, ROWLOCK) one at a time; config error or app mode → `skipped` with reason; Accepted → `sent`; else `failed` (not retried); one `receipt` log line each (Reference = M-Pesa code).

- [ ] **Step 1: Failing tests** (SMS gateway stub as in AccountNumberSmsTests; template `Dear <Customer Name>, KSh <Paid> received for <Month>, code <Code>. Balance <Bal>.`):
  - `AutoMatchSendsOneReceiptToTheCustomer`: one gateway payload to 2547… of contact1, text with "February", code and balance; log `receipt` done; second Drain sends nothing.
  - `ManualMatchSendsAReceipt`: FromApi 0 row matched through `/api/mpesa/{id}/match` → one receipt.
  - `ReceiptOffSendsNothing`: SendPaymentReceipt 0 → no queue row.
  - `SmsNotAllowedIsSkipped` and `MissingTemplateIsSkipped`: queue row skipped, log skipped with the exact copy.
  - `BuyGoodsUnmatchedGetsThanks`: Buy Goods, no candidate, PAYMENT RECEIVED template → payload to the paying number; later manual match sends no second SMS.
  - `GatewayDownMarksFailed` (Review Focus 5): Unreachable → row failed, log failed, payment still posted; next receipt still sent.
- [ ] **Step 2: Run** `t.sh "PaymentReceiptTests"` → FAIL.
- [ ] **Step 3: Implement** per Interfaces.
- [ ] **Step 4: Run** `t.sh "PaymentReceiptTests|AutoMatchTests|AccountNumberSms|MessageTemplate"` → PASS.
- [ ] **Step 5: Commit** `feat(receipts): queue and send M-Pesa payment receipts`.

### Task 4: Screens, handoff, full suite

**Files:**
- Modify: `frontend/src/app/api.ts`, `frontend/src/app/features/settings/payment-links-dialog.component.ts` (checkbox "Match received payments automatically"), settings card line ("Auto matching: On/Off"), automation log kind filter (`match` "Matching", `receipt` "Receipts"), message template token help (`<Code>` "M-Pesa code")
- Create: `docs/modules/M24-auto-matching-receipts-handoff.md`; Modify: `PROGRESS.md` ("# Latest: M24", M23 → "# Previous:")

- [ ] **Step 1:** Frontend changes; strict tsc `npx tsc -p tsconfig.app.json --noEmit --noUnusedLocals --noUnusedParameters` → clean; `npm run build -- --configuration development` → OK.
- [ ] **Step 2:** Browser QA (stubbed API): dialog checkbox round-trips, log filter lists the two kinds, no page scroll at 1366×768, no console errors.
- [ ] **Step 3:** Handoff doc (what changed, before you test: migration 024, templates to create, checklist, test counts) and PROGRESS.
- [ ] **Step 4:** Full suite `t.sh ""` → all pass, leftover=0.
- [ ] **Step 5: Commit** `feat(auto-match): settings, log filters and M24 handoff`.
