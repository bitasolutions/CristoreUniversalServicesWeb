# Automation Simulator Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** An Admin-only Automation simulator. It previews what intake, auto-matching and the receipt SMS would do with a made-up M-Pesa payment (rehearse and undo), previews this month's reminders, offers Pull now, and allows a real test run on allow-listed test databases.

**Architecture:**
- The intake and matching steps are split so their bodies run inside a caller's transaction. `SqlAutomationSimulator` runs both inside one transaction, reads back what they wrote, and always rolls back.
- The reminder preview reuses the read-only M19 `Preview`.
- Real runs post a normal callback row (`SIM…`) and let the existing background jobs work. They are gated by `Simulator:RealRun` plus the `Simulator:RealRunDatabases` allowlist.

**Tech Stack:** .NET 10 minimal API, Dapper, SQL Server 2014, xUnit internal SQL tests; Angular 22 zoneless signals, Tailwind 4.

**Spec:** `docs/superpowers/specs/2026-12-25-automation-simulator-design.md`

## Global Constraints

- SQL Server 2014: no STRING_AGG, no CREATE OR ALTER. No migration (none is needed).
- Admin only: endpoints use `.RequireAuthorization("admin")`; the route uses `adminGuard`.
- A preview leaves nothing behind: no payment, posted month, queued SMS, log line, audit row or changed setting.
- The real run never reaches a database not listed in `Simulator:RealRunDatabases` (empty by default). Production never maps it.
- Simulated transaction ids: `SIM` + 7 upper-case letters/digits.
- Banner copy: "Preview — nothing was saved or sent."
- 403 copy: "Real test runs are only allowed on test databases."
- Reminder-off label: "Monthly reminders are off — this is what would be sent if switched on".
- Times are in EAT (`BusinessTime`). Test data uses made-up names and numbers.
- UI: modal forms, no outside-click dismissal, no page/document scroll.
- Existing M22/M24/M25 tests must pass unchanged.

## Review Focus

1. The rehearsal fails half way (SQL error while posting): nothing is left behind, and the error is shown as a failed step. Test `RehearsalErrorLeavesNothing` (Task 1).
2. Auto matching off with no override, Buy Goods: the preview shows "Auto matching is off" and the Buy Goods thanks message that intake queues. Test `PreviewAutoMatchOffBuyGoodsShowsThanks` (Task 1).
3. Allowlist: matching ignores letter case. A database not listed gets 403 even with `Simulator:RealRun=true`. Tests `RealRunRefusedOffAllowlist` and `RealRunAllowedOnListedDatabase` (Task 2).
4. Run reminders now when this month already ran: no second batch, and "already ran". Test `RunNowTwiceQueuesOnce` (Task 2).
5. The reminder preview writes nothing (no batch, no run row, no log). Test `ReminderPreviewLeavesNothing` (Task 2).

---

### Task 1: Payment preview (rehearse and undo)

**Files:**
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlPaymentIntakeStore.Processing.cs` (extract the body of `ProcessOne`)
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlBillingStore.AutoMatch.cs` (extract the body of `MatchOne`; `FindCustomer` becomes `internal`)
- Create: `src/CristoreServicesManagement.Contracts/AutomationSimulator.cs`
- Create: `src/CristoreServicesManagement.Application/IAutomationSimulator.cs`
- Create: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlAutomationSimulator.cs`
- Modify: `src/CristoreServicesManagement.Api/Program.cs` (DI and endpoint)
- Test: `tests/CristoreServicesManagement.Tests/AutomationSimulatorTests.cs`

**Interfaces:**
- Produces (Contracts):
  ```csharp
  public sealed record SimulatedPaymentInput(string? Mode, decimal Amount, string? Phone, string? Name, string? Account,
      DateTime? PaidAtEat, bool AsIfAutoMatch, bool AsIfReceipts);           // Mode: "paybill" | "buygoods" | null = company's
  public sealed record SimulationStep(string Key, string State, string Message); // Key: received|matched|posted|acknowledgement; State: done|skipped|not-reached|failed
  public sealed record SimulatedCandidate(string Account, string Name);
  public sealed record SimulatedPosting(string Account, string Name, int Year, int Month, decimal Amount, decimal? OwedBefore, decimal? OwedAfter);
  public sealed record SimulatedReceipt(string Kind, string Status, string? Phone, string Message, string? Error); // Kind: receipt|thanks
  public sealed record SimulatedLogLine(string Kind, string Status, string? Account, string Message);
  public sealed record PaymentSimulation(string TransactionId, bool Paybill, IReadOnlyList<SimulationStep> Steps,
      string? MatchReason, IReadOnlyList<SimulatedCandidate> Candidates, SimulatedPosting? Posting,
      IReadOnlyList<SimulatedReceipt> Receipts, IReadOnlyList<SimulatedLogLine> Log);
  ```
- Produces (Application): `public interface IAutomationSimulator { Task<PaymentSimulation> PreviewPayment(SimulatedPaymentInput input, CancellationToken ct); }` (Task 2 adds members).
- Produces (Infrastructure, internal):
  - `SqlPaymentIntakeStore.StoreInTransaction(SqlConnection c, DbTransaction tx, int inboxId, CancellationToken ct) -> Task<bool>`: the current body of ProcessOne between reading the row and commit. Returns false when the row is not pending. Throws the same exceptions ProcessOne catches.
  - `SqlBillingStore.MatchInTransaction(SqlConnection c, DbTransaction tx, int inboxId, CancellationToken ct) -> Task<MatchResult?>`: BillingLock, row read, Decide, thanks, inbox update and log, without begin or commit. `internal sealed record MatchResult(string State, AutomationLogEntry Entry, string? Account, string? Name, string? Reason, int Year, int? Month, int Candidates)`.
  - `SqlBillingStore.FindCustomer` becomes `internal static`. Its `PendingMatch` input is built by the simulator from the stored row.
- Produces (API): `POST /api/automation/simulate/payment` (admin) → 200 `PaymentSimulation`; 400 `{ error }` on invalid input.

- [ ] **Step 1: Write the failing tests** in `AutomationSimulatorTests.cs` (`[Collection("Internal tenant SQL")]`, `[InternalSqlFact]`). Reuse `AutoMatchTests.Start/Reset/Result/LastLog` and the `S` handle (make them `internal` where they are not).
  - `PreviewLeavesNothing`
    - Snapshot `COUNT(*)` of payment_inbox, mpesa_details, regular_payment, payment_receipt_queue, automation_log and app.AuditEvents, plus the `company_details` AutoMatch/SendPaymentReceipt and `tblMpesaApiAuth` IsPaybill values.
    - POST a Paybill preview with the customer's system account number; assert the counts and values are identical afterwards.
    - Assert the response has `TransactionId` matching `^SIM[A-Z0-9]{7}$` and steps received=done, matched=done, posted=done, acknowledgement=done.
  - `PreviewAgreesWithRealJob`, for each case: Paybill by system account number, by ID number, by phone; Buy Goods by M-Pesa name, by phone; 2 candidates; no match.
    - Run the preview, then post the same payment as a real callback (`S.Pay`), drain, and read `AutoMatchTests.Result` and `LastLog`.
    - Assert the preview's `Posting.Account` and `Month` equal the real ones, its match log message equals the real log message, and `Receipts[0].Message` equals the real queued receipt message.
    - For 2 candidates: `Candidates.Count == 2` and matched=skipped "2 candidates".
  - `OverridesStayInsidePreview`: a company with auto matching off, receipts off, Paybill.
    - Preview with Mode="buygoods", AsIfAutoMatch, AsIfReceipts: matched=done by "M-Pesa name".
    - Afterwards the three settings still read off/off/Paybill.
  - `PreviewAutoMatchOffBuyGoodsShowsThanks`: Buy Goods, auto matching off, no overrides, with a "payment received" template.
    - matched=skipped "Auto matching is off".
    - `Receipts` holds one `thanks` row with the rendered text.
  - `RehearsalErrorLeavesNothing`
    - Create `TRIGGER dbo.tr_sim_fail ON dbo.regular_payment AFTER INSERT AS RAISERROR('sim fail',16,1)`; drop it in `finally`.
    - Preview a matching payment: the response is 200 with posted step State="failed" and Message containing "sim fail".
    - Counts are unchanged.
  - `PreviewIsAdminOnly`: a user with every permission but not Admin gets 403.
  - `PreviewValidates`: Amount 0 gives 400 "Amount must be more than 0."; Mode "x" gives 400 "Mode: paybill or buygoods."

- [ ] **Step 2: Run them to verify they fail**
  Run: `bash /c/Users/devcom/AppData/Local/Temp/claude/s/018375763546/scratchpad/t.sh "FullyQualifiedName~AutomationSimulatorTests"`
  Expected: build error or 404s (the endpoint does not exist).

- [ ] **Step 3: Extract `StoreInTransaction` and `MatchInTransaction`**
  - ProcessOne and MatchOne keep their own begin, commit and catch, and call the new methods.
  - Run `t.sh "FullyQualifiedName~PaymentInboxProcessingTests|FullyQualifiedName~AutoMatchTests|FullyQualifiedName~PaymentReceiptTests|FullyQualifiedName~PaymentIntakeEndpointTests|FullyQualifiedName~EquityIntakeTests"`. Expected: all pass, unchanged.

- [ ] **Step 4: Implement `SqlAutomationSimulator.PreviewPayment`**
  Constructor: `(ITenantConnectionFactory, TimeProvider, SqlPaymentIntakeStore intake, SqlBillingStore billing)`. Order of work:
  1. Validate the input.
  2. Open a connection and begin a transaction.
  3. Apply the overrides with UPDATEs.
  4. Remember the max automation_log id and the max payment_receipt_queue id.
  5. Insert the inbox row through the same SQL as `Receive`. Source `c2b`; payload built like an M-Pesa C2B confirmation: TransID, TransTime yyyyMMddHHmmss in EAT, TransAmount, BusinessShortCode = `StoreSql.Paybill` or "", BillRefNumber, MSISDN, FirstName = name.
  6. `StoreInTransaction`.
  7. For the matched customer, read the owed balance before via `SqlBillingStore.ReminderSources`.
  8. `MatchInTransaction` (when it returns 2+ candidates, call `FindCustomer` to list them).
  9. Read the balance after; read the log and queue rows above the remembered ids.
  10. Build the steps.
  11. Always `RollbackAsync`, in `finally`.

  An exception thrown inside step 6 or 8 marks that step `failed` with the message, and the later steps `not-reached`.
  Register it scoped (`AddScoped<SqlBillingStore>` as the concrete type for the simulator only). Map the endpoint with `.RequireAuthorization("admin")`.

- [ ] **Step 5: Run the tests to verify they pass**
  Run: `t.sh "FullyQualifiedName~AutomationSimulatorTests"`. Expected: all pass, `leftover=0` after the guarded drop.

- [ ] **Step 6: Commit**
  ```bash
  git add src tests/CristoreServicesManagement.Tests/AutomationSimulatorTests.cs
  git commit -m "feat(simulator): payment preview by rehearse and undo"
  ```

### Task 2: Reminder preview, Pull now and real test runs

**Files:**
- Modify: `src/CristoreServicesManagement.Contracts/AutomationSimulator.cs`, `src/CristoreServicesManagement.Application/IAutomationSimulator.cs`, `src/CristoreServicesManagement.Application/ISmsReminders.cs`
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlSmsReminderStore.Monthly.cs` (PreviewMonth, RunNow)
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlAutomationSimulator.cs` (RealRunAllowed, QueueTestPayment)
- Modify: `src/CristoreServicesManagement.Api/Program.cs`
- Test: `tests/CristoreServicesManagement.Tests/AutomationSimulatorTests.cs`

**Interfaces:**
- Consumes: Task 1's `IAutomationSimulator`, `SimulatedPaymentInput`, and `SqlPaymentIntakeStore.Receive`.
- Produces:
  ```csharp
  public sealed record ReasonCount(string Reason, int Count);
  public sealed record MonthlyReminderPreview(bool Enabled, int? TemplateId, string? TemplateTitle, string? BlockedReason,
      int Owing, int Eligible, int Skipped, IReadOnlyList<ReasonCount> SkipReasons, IReadOnlyList<SmsReminderRecipient> Rows); // Rows: first 200
  public sealed record RealRunStatus(bool Allowed, string? Reason);
  public sealed record TestPaymentQueued(string TransactionId);
  public sealed record ReminderRunNowResult(string Outcome, string Message);  // Outcome: started|already-ran|off|blocked|nothing-owed
  public sealed record PullNowResult(int Fetched);
  ```
  - `enum MonthlyRunOutcome` gains `AlreadyRan` and `Off`.
  - `IMonthlyReminderStore` gains `Task<MonthlyReminderPreview> PreviewMonth(int? templateId, CancellationToken ct)` and `Task<MonthlyRunOutcome> RunNow(CancellationToken ct)`.
  - `IAutomationSimulator` gains `Task<RealRunStatus> RealRunStatus(CancellationToken ct)` and `Task<TestPaymentQueued> QueueTestPayment(SimulatedPaymentInput input, Actor actor, CancellationToken ct)` (overrides ignored).
  - `public sealed record SimulatorOptions(bool RealRun, IReadOnlyList<string> Databases)`, a singleton built from config:
    - `RealRun = !IsProduction() && GetValue("Simulator:RealRun", IsDevelopment())`;
    - `Databases = Simulator:RealRunDatabases` (string array, default empty).
  - Endpoints (all admin):
    - `GET /api/automation/simulate/reminders?templateId=`;
    - `POST /api/automation/pull-now`, which calls `PaymentPull.RunTenant(currentTenantId)` then `IPaymentInboxSignal.Signal()`;
    - `GET /api/automation/simulate/real-run`;
    - mapped only when `SimulatorOptions.RealRun`: `POST /api/automation/simulate/real-run/payment` (wakes the inbox), and `POST /api/automation/simulate/real-run/reminders` (wakes `SmsReminderQueue` on started).
  - Both real-run POSTs return 403 `{ error: "Real test runs are only allowed on test databases." }` unless the connection's `Database` is in `Databases` (OrdinalIgnoreCase, trimmed). They write audit events "SimulatedPayment" / "SimulatedReminderRun".

- [ ] **Step 1: Write the failing tests**
  - `ReminderPreviewLeavesNothing`
    - Two owing customers and one not owing, monthly reminders off, template chosen.
    - Assert `Enabled=false`, `Owing=2`, `Rows.Count=2`, and the messages are rendered.
    - Assert sms_reminder_batch, monthly_reminder_run and automation_log counts are unchanged.
  - `ReminderPreviewWithoutTemplate`: `BlockedReason == "Choose the SMS template for monthly reminders."`; with `templateId` given, the rows are rendered.
  - `RealRunRefusedOffAllowlist`: host Settings `Simulator:RealRun=true`, `Simulator:RealRunDatabases:0=OtherDb`. POST payment gives 403 with the copy; inbox count is unchanged.
  - `RealRunAllowedOnListedDatabase`
    - List TenantA's catalog name in upper case.
    - POST payment gives 200 with a `SIM…` id; draining the inbox posts it (`AutoMatchTests.Result`); one AuditEvents row "SimulatedPayment".
    - `GET real-run` gives `Allowed=true`.
  - `RealRunNotMappedByDefault`: in the default Testing host (RealRun false), POST payment gives 404 and `GET real-run` gives `Allowed=false`.
  - `RunNowTwiceQueuesOnce`: reminders enabled with a template, the day not due.
    - The first POST gives `started` and one automatic batch.
    - The second gives `already-ran` "This month's reminders already ran.", and there is still one batch.
  - `RunNowWhenOff`: `off` "Monthly reminders are off." and no batch.
  - `PullNowIsAdminOnly`: 403 for non-Admin. With the existing PaymentPullTests gateway stub, Admin gets 200 `Fetched` equal to the stub's payment count.

- [ ] **Step 2: Run them to verify they fail**
  Run: `t.sh "FullyQualifiedName~AutomationSimulatorTests"`
  Expected: the new tests fail (404 or missing members); the Task 1 tests still pass.

- [ ] **Step 3: Implement**
  - `PreviewMonth`: a read transaction with no BillingLock. Use `OwingRows`, then `Preview` in chunks of 5000, exactly as `RunDue`. Group the reasons of ineligible items. Roll back.
  - `RunNow`: the body of `RunDue` with `ignoreSchedule: true`.
    - It skips `IsDue` but returns `Off` when not enabled.
    - It returns `AlreadyRan` when the month's run row is `sending` or `done`.
    - A `blocked` row is retried regardless of `attemptdate`.
    - `RunDue` keeps its behaviour; the M25 tests stay unchanged.
  - Map outcomes to `ReminderRunNowResult` messages:
    - started: "Monthly reminders queued.";
    - already-ran: "This month's reminders already ran.";
    - off: "Monthly reminders are off.";
    - blocked: "Monthly reminders not sent: see the Automation log.";
    - nothing-owed: "Nobody owes this month.".

- [ ] **Step 4: Run the tests to verify they pass**
  Run: `t.sh "FullyQualifiedName~AutomationSimulatorTests|FullyQualifiedName~MonthlyReminderTests|FullyQualifiedName~PaymentPullTests"`. Expected: all pass.

- [ ] **Step 5: Commit**
  ```bash
  git add src tests/CristoreServicesManagement.Tests/AutomationSimulatorTests.cs
  git commit -m "feat(simulator): reminder preview, pull now and gated real test runs"
  ```

### Task 3: Simulator screen and handoff

**Files:**
- Modify: `frontend/src/app/core/api.ts` (types mirroring the Task 1–2 records)
- Modify: `frontend/src/app/features/automation/automation.service.ts` (methods per endpoint)
- Create: `frontend/src/app/features/automation/automation-simulator.component.ts`
- Modify: `frontend/src/app/app.routes.ts` (`automation-simulator`, `[sessionGuard, adminGuard]`, title "Automation simulator · Cristore Services Management")
- Modify: the screen or card that links to Automation log (add an "Automation simulator" link beside it, Admin only)
- Create: `docs/modules/M26-automation-simulator-handoff.md`; Modify: `PROGRESS.md` ("# Latest: M26…", M25 becomes "# Previous:")

**Interfaces:**
- Consumes: the endpoints and records of Tasks 1–2.

- [ ] **Step 1: Build the screen**
  - **Tabs:** Payment / Reminders / Real test run; the last is shown only when `GET real-run` reports `Allowed`.
  - **Payment tab**
    - Form fields: mode (Company's / Paybill / Buy Goods), amount, phone, payer name, account typed (Paybill only), paid at.
    - **Fill from customer:** a search through the existing customers list API that fills phone, M-Pesa name and system account number.
    - The two "As if…" checkboxes.
    - **Preview** button, with a **Pull now** button beside it.
    - Result: the numbered steps with their state, candidates, the posting with owed before/after, the receipts with phone and full text, and the log lines, under the banner copy.
  - **Reminders tab:** a template picker defaulting to the saved one, counts, grouped skip reasons, a rows table, and the off label.
  - **Real test run tab**
    - The payment form without overrides, and the warning "This saves a real payment and really sends the receipt SMS."
    - After queueing, poll `GET /api/automation-log?search=<id>` every 2 s for up to 2 minutes and list the lines.
    - A link to Billing › Payments for Reverse.
    - **Run reminders now** behind a confirmation dialog stating the Owing count from the reminder preview.
  - Scrolling stays inside the panels.

- [ ] **Step 2: Verify the build**
  Run: `cd frontend && npx tsc -p tsconfig.app.json --noEmit && npx ng build --configuration development`. Expected: no errors.

- [ ] **Step 3: Browser QA** with the stubbed API (the existing `serve.mjs` and `run-qa2.cjs` pattern). Check:
  - the preview steps render;
  - the banner is shown;
  - the real-run tab is hidden when not allowed;
  - no document scroll;
  - no console errors.

  Take a screenshot and look at it.

- [ ] **Step 4: Write the M26 handoff** with:
  - what it does;
  - the gate: `Simulator:RealRun` and `Simulator:RealRunDatabases`, with an example listing `CristoreServicesManagement_Test` and a warning not to list live companies;
  - a manual test checklist;
  - test counts.

  Update PROGRESS.md.

- [ ] **Step 5: Full suite and commit**
  Run: `t.sh ""`. Expected: all pass, `leftover` dropped to 0.
  ```bash
  git add frontend/src docs/modules/M26-automation-simulator-handoff.md PROGRESS.md
  git commit -m "feat(simulator): automation simulator screen and M26 handoff"
  ```
