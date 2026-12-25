# Monthly Balance Reminders Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Once a month, on a company-chosen day and time, a hosted service queues the M19 balance reminder SMS for everyone who owes; the existing M19 background sender sends it; every step is in the automation log.

**Architecture:** Migration 025 adds reminder settings to `company_details`, an `automatic` flag on `sms_reminder_batch` and a `monthly_reminder_run` table (one row per month). A new `IMonthlyReminderStore` (partial of `SqlSmsReminderStore`, reusing its private `Preview`) builds the month's automatic batch; `Dispatch` logs per recipient when the batch is automatic. A new `MonthlyReminderScheduler` singleton + `MonthlyReminderDispatcher` hosted service checks each tenant every 5 minutes and wakes `SmsReminderQueue`.

**Tech Stack:** .NET 10 minimal API, Dapper, SQL Server 2014, xUnit internal SQL tests, Angular 22 zoneless signals + Tailwind 4.

**Spec:** `docs/superpowers/specs/2026-12-25-monthly-balance-reminders-design.md`

## Global Constraints

- SQL Server 2014: no `CREATE OR ALTER`, no `STRING_AGG`; migration `database/universal/025_monthly_reminders.sql`, additive, every object guarded (`COL_LENGTH`/`OBJECT_ID`), `SET XACT_ABORT ON`.
- Runtime grants: `monthly_reminder_run` SELECT, INSERT, UPDATE to `app_runtime`; nothing else widened.
- All business dates/times in EAT via `BusinessTime` / `TimeProvider` clock; never `DateTime.Now`.
- Background work per tenant in its own scope via `ITenantContextResolver.ResolveByIdAsync`.
- Automatic actions write `AutomationLogSql.Write` with `ActorId = null`; never `app.AuditEvents`.
- Day 1–28; time `HH:mm` 00:00–23:59, default `"09:00"`; poll 5 minutes; flag `MonthlyReminders:BackgroundScheduling` (default `!IsEnvironment("Testing")`).
- Log kind `AutomationKinds.Reminder = "reminder"`, label "Reminders".
- Copy: per-recipient done line `Monthly reminder sent (KSh {balance:N2})`; summary `{MMMM} {yyyy}: {sent} sent, {skipped} skipped, {failed} failed`; help line "Turning this on, or changing the day, starts from the next scheduled day; it does not send for a day that has already passed."
- UI: no page/document scroll; modal dialog with no outside-click dismissal.
- Test DBs only; drop leftovers matching `CristoreServicesManagement_Internal_<12hex>_(Master|A|B)` only.

## Review Focus

1. Two scheduler passes at the same moment (two API instances) → exactly one run row and one batch for the month (unique key + billing lock). Test: `RunDueTwiceQueuesOnce`.
2. Switching on after this month's moment → nothing sent until next month. Test: `EnablingAfterTheDayWaitsForNextMonth`.
3. Customer pays between queueing and sending → item Blocked, failed log line, no SMS. Test: `PaymentAfterQueueingBlocksThatReminder`.
4. SMS API not configured on the day → run `blocked`, one failed line, retried once next day and succeeds when fixed. Test: `BlockedRunRetriesNextDay`.
5. Month rollover: a run never catches up into the next month (on the 1st, last month's missed run is not sent). Test: `MissedMonthIsNotSentNextMonth`.
6. A tenant that has not switched reminders on (default Off) → the scheduler creates no run row, no batch, no log line and sends nothing, even long after the day. Tests: `OffTenantIsNeverTouched`, `SchedulerSkipsTenantWithRemindersOff`.
7. Switched off while the month's list is sending → remaining automatic recipients Skipped "Monthly reminders are switched off.", no SMS; manual M19 lists unaffected. Test: `SwitchingOffStopsQueuedAutomaticReminders`.

---

### Task 1: Migration 025, contracts and settings API

**Files:**
- Create: `database/universal/025_monthly_reminders.sql`
- Modify: `tests/CristoreServicesManagement.Tests/IsolatedTenantDatabases.cs` (run 025 after 024)
- Create: `src/CristoreServicesManagement.Contracts/MonthlyReminders.cs`
- Modify: `src/CristoreServicesManagement.Contracts/Automation.cs` (add `Reminder`)
- Create: `src/CristoreServicesManagement.Domain/MonthlyReminderRules.cs`
- Modify: `src/CristoreServicesManagement.Application/ISmsReminders.cs` (add `IMonthlyReminderStore`)
- Create: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlSmsReminderStore.Monthly.cs` (settings part only in this task)
- Modify: `src/CristoreServicesManagement.Api/Program.cs` (DI + 2 endpoints)
- Test: `tests/CristoreServicesManagement.Tests/MonthlyReminderTests.cs`

**Interfaces:**
- Produces (Contracts):
  - `record MonthlyReminderSettingsView(bool Enabled, int Day, string Time, int? TemplateId, string? TemplateTitle, MonthlyRunSummary? LastRun, DateTime? NextRunEat, string Version)`
  - `record MonthlyReminderSettingsUpdate(bool Enabled, int Day, string Time, int? TemplateId, string Version)`
  - `record MonthlyRunSummary(int Year, int Month, string Status, int Queued, int Skipped, int? Sent, int? Failed, string? Message)`
  - `AutomationKinds.Reminder = "reminder"`
- Produces (Domain, `MonthlyReminderRules`, pure):
  - `static DateTime ScheduledEat(int year, int month, int day, string time)` → EAT wall-clock moment
  - `static bool IsDue(DateTime nowEat, int day, string time, DateTime? sinceEat)` → `nowEat ≥ scheduled(this month)` and (`sinceEat` null or `scheduled ≥ sinceEat`)
  - `static DateTime NextRunEat(DateTime nowEat, int day, string time, DateTime? sinceEat, bool ranThisMonth)`
  - `static (int Day, string Time) Validate(int day, string? time)` → throws `ArgumentException("Day: 1 to 28.")` / `("Time: HH:mm, 00:00 to 23:59.")`
- Produces (Application): `interface IMonthlyReminderStore { Task<MonthlyReminderSettingsView> Settings(CancellationToken ct); Task<MonthlyReminderSettingsView> SaveSettings(MonthlyReminderSettingsUpdate update, Actor actor, CancellationToken ct); Task<MonthlyRunOutcome> RunDue(CancellationToken ct); Task<int> FinishRuns(CancellationToken ct); }` and `enum MonthlyRunOutcome { NotDue, Started, Blocked, NothingOwed }` (RunDue/FinishRuns implemented in Task 2; Task 1 throws `NotImplementedException` for them).
- Migration objects: `company_details.ReminderEnabled bit NOT NULL CONSTRAINT DF_company_details_ReminderEnabled DEFAULT 0`, `ReminderDay tinyint NULL`, `ReminderTime char(5) NULL`, `ReminderTemplateId int NULL`, `ReminderSinceUtc datetime2 NULL`; `sms_reminder_batch.automatic bit NOT NULL CONSTRAINT DF_sms_reminder_batch_automatic DEFAULT 0`; `dbo.monthly_reminder_run` exactly as the spec's column list with `CK_monthly_reminder_run_status CHECK (status IN ('sending','done','blocked'))`, `UQ_monthly_reminder_run_month UNIQUE([year],[month])`.

- [ ] **Step 1: Write failing tests** in `MonthlyReminderTests.cs` (`[Collection("Internal tenant SQL")]`, `[InternalSqlFact]`, host built with `TenantApiHost` and a fixed `Clock`):
  - `RulesScheduleAndCatchUp` (pure): `IsDue(5 Mar 2033 08:59, 5, "09:00", null)` false; `09:00` true; `20 Mar` true; `IsDue(20 Mar 09:00, 5, "09:00", since: 10 Mar)` false; `NextRunEat(20 Mar, 5, "09:00", since 10 Mar, false)` = 5 Apr 2033 09:00; `Validate(29, "09:00")` throws "Day: 1 to 28."; `Validate(5, "24:00")` throws.
  - `SettingsRoundTrip`: admin GET returns `Enabled=false, Day=1, Time="09:00"`; PUT `{Enabled:true, Day:5, Time:"08:30", TemplateId:<sms template>, Version}` → GET returns those values and a new Version; stale Version PUT → 409.
  - `EnablingRequiresTemplate`: PUT Enabled with `TemplateId=null` → 400 "Choose the SMS template for monthly reminders."; with a WhatsApp-type id → same 400.
  - `SinceUtcMovesOnlyWhenScheduleChanges`: enabling sets `ReminderSinceUtc` = clock now; saving again with same day/time leaves it; changing the day updates it; switching off leaves it.
- [ ] **Step 2: Run** `bash …/scratchpad/t.sh "MonthlyReminderTests"` — Expected: build errors / FAIL (types missing).
- [ ] **Step 3: Implement** migration 025 (+ register in `IsolatedTenantDatabases` after 024), contracts, `MonthlyReminderRules`, `Settings`/`SaveSettings` in `SqlSmsReminderStore.Monthly.cs` (Version = `Version(new{…})` over the five columns; audit `MonthlyRemindersSaved` with the new values), DI `IMonthlyReminderStore → SqlSmsReminderStore`, endpoints `GET /api/settings/monthly-reminders` (`settings.read`) and `PUT` (`settings.write`). `LastRun` = latest run row; `NextRunEat` null when off.
- [ ] **Step 4: Run** the same filter — Expected: 4 passed, `leftover=0`.
- [ ] **Step 5: Commit** `feat(reminders): migration 025 and monthly reminder settings`.

### Task 2: Building and finishing the monthly run; per-recipient log

**Files:**
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlSmsReminderStore.Monthly.cs` (`RunDue`, `FinishRuns`)
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlSmsReminderStore.cs` (`Saved` gets `Automatic`; `Dispatch` logs when automatic; `Preview` stays private and is reused)
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlBillingStore.Reminders.cs` (add `internal static Task<int[]> OwingRows(SqlConnection c, DbTransaction tx, DateTime today, CancellationToken ct)`: current-year `balance.idbalance` of Active customers with `MonthlyCte` balance > 0, ordered by id)
- Test: `tests/CristoreServicesManagement.Tests/MonthlyReminderTests.cs`

**Interfaces:**
- Consumes: Task 1 settings columns, `IMonthlyReminderStore`, `MonthlyRunOutcome`, `MonthlyReminderRules.IsDue`.
- Produces: `RunDue` (returns `Started` only when a batch with ≥1 Pending item was inserted), `FinishRuns` (returns runs finished), log lines per spec.

`RunDue` order: read settings → `NotDue` unless on and `IsDue` → Serializable tx + `BillingLock.Take` → existing run for (year, month): `sending`/`done` → `NotDue`; `blocked` with `attemptdate = today` → `NotDue` → config/template/app-mode check (blocked → upsert row `blocked`, `attemptdate=today`, `message`, one `failed` log "Monthly reminders not sent: {reason}", return `Blocked`) → `OwingRows` → none: insert `done` row, summary log, `NothingOwed` → `Preview(c, tx, new(templateId, rows, null, null), config, ct)` → insert batch (`actorid=0, automatic=1`, `previewversion=preview.Version`) and items as in `Create` → `skipped` log line per ineligible item with its reason → upsert run row `sending` with `batchid`, `queued`, `skipped` → commit → `Started`.

`Dispatch` gate: when `saved.Automatic` and `company_details.ReminderEnabled = 0`, the claimed item is set `Skipped` "Monthly reminders are switched off." (no Preview, no HTTP) with a `skipped` log line. Manual batches never read this setting.

`Dispatch` addition: after the final state is known (blocked before send, or gateway outcome), if `saved.Automatic`, write one log line (`done` "Monthly reminder sent (KSh {balance:N2})" for Accepted, else `failed` with the description), with customer account and mobile. Load account/balance with the pending item.

`FinishRuns`: for each `sending` run whose batch has no `Pending`/`Dispatching` item, or whose `expiresutc ≤ now` (first mark remaining `Pending` items `Blocked` "This batch expired…" with a failed log line each) → count Accepted (sent), Skipped (skipped), others (failed) → `status='done'`, `finishedutc`, summary log line (`done`).

- [ ] **Step 1: Write failing tests** (clock 5 Mar 2033 09:00 EAT; SMS settings + template `"Dear <Customer Name>, balance <Bal>."` as in `PaymentReceiptTests.Begin`; `M13.Customer` / `M13.Row` for data; send by `SmsReminderQueue.DrainTenant`):
  - `RunQueuesOwingCustomersAndSends`: 2 owing (one SMS-allowed, one not), 1 paid-up → `RunDue` = Started; batch automatic, 1 Pending + 1 Skipped; paid-up absent; drain → 1 gateway payload with the rendered balance; `FinishRuns` = 1; log has 1 `skipped` "The customer has not allowed SMS messages.", 1 `done` "Monthly reminder sent (KSh …)", summary "March 2033: 1 sent, 1 skipped, 0 failed".
  - `RunDueTwiceQueuesOnce`: two `RunDue` calls (also two concurrent `Task.WhenAll`) → one run row, one batch, second returns NotDue.
  - `EnablingAfterTheDayWaitsForNextMonth`: enable on 20 Mar (day 5) → `RunDue` NotDue; clock 5 Apr 09:00 → Started.
  - `NotDueBeforeTime`: 5 Mar 08:59 → NotDue, no run row.
  - `PaymentAfterQueueingBlocksThatReminder`: RunDue, then post a payment clearing the balance (`M13.Row` update or receive payment), drain → no payload, item Blocked, `failed` log line.
  - `BlockedRunRetriesNextDay`: no SMS settings → `Blocked`, run `blocked`, one failed line; second call same day NotDue, no new line; add settings, clock +1 day → Started.
  - `MissedMonthIsNotSentNextMonth`: enabled since Feb, clock 1 Apr 00:05 with day 28 → NotDue (March missed, no March run created); `Settings().LastRun` null.
  - `NothingOwedWritesDoneSummary`: no owing customers → NothingOwed, run `done`, summary "March 2033: 0 sent, 0 skipped, 0 failed".
  - `ManualListsDoNotWriteAutomationLog`: an M19 manual Create + drain writes no `reminder` log lines.
  - `OffTenantIsNeverTouched`: settings left at default (Off), owing customers, clock 5 Mar 2033 09:00 and again 28 Mar → `RunDue` = NotDue each time; no `monthly_reminder_run` row, no automatic batch, no `reminder` log line, no gateway payload.
  - `SwitchingOffStopsQueuedAutomaticReminders`: 2 owing, `RunDue` Started, save settings Off, drain → 0 payloads, both items Skipped "Monthly reminders are switched off.", 2 `skipped` log lines; `FinishRuns` → summary "March 2033: 0 sent, 2 skipped, 0 failed"; a manual M19 list created afterwards still sends.
- [ ] **Step 2: Run** filter `MonthlyReminderTests` — Expected: the 11 new tests FAIL (NotImplementedException / assertions).
- [ ] **Step 3: Implement** as above.
- [ ] **Step 4: Run** filter `MonthlyReminderTests|SmsReminder` — Expected: all pass, `leftover=0`.
- [ ] **Step 5: Commit** `feat(reminders): monthly run queues automatic reminder lists`.

### Task 3: Hosted scheduler

**Files:**
- Create: `src/CristoreServicesManagement.Api/Messaging/MonthlyReminderScheduler.cs` (`MonthlyReminderScheduler` + `MonthlyReminderDispatcher`)
- Modify: `src/CristoreServicesManagement.Api/Program.cs` (singleton; hosted service behind `MonthlyReminders:BackgroundScheduling`)
- Test: `tests/CristoreServicesManagement.Tests/MonthlyReminderTests.cs`

**Interfaces:**
- Consumes: `IMonthlyReminderStore.FinishRuns`, `RunDue`; `SmsReminderQueue.Wake()`.
- Produces: `public sealed class MonthlyReminderScheduler(IServiceScopeFactory scopes, SmsReminderQueue queue, ILogger<MonthlyReminderScheduler> logger)` with `Task DrainAll(CancellationToken)` and `Task<MonthlyRunOutcome> DrainTenant(Guid tenantId, CancellationToken)` (FinishRuns then RunDue; Wake on Started); `MonthlyReminderDispatcher : BackgroundService` polling every `TimeSpan.FromMinutes(5)`, first pass immediately, per-tenant failures logged once per outage (copy the `failing` set pattern of `SmsReminderQueue`). No Wake and no work for a tenant whose setting is Off.

- [ ] **Step 1: Write failing tests:**
  - `SchedulerStartsRunForTenant`: `Services.GetRequiredService<MonthlyReminderScheduler>().DrainTenant(tenantId)` = Started; then `SmsReminderQueue.DrainTenant` sends 1.
  - `SchedulerSkipsTenantWithRemindersOff`: tenant A On, tenant B Off (both with owing customers, past the day) → `DrainAll` starts A's run only; tenant B has no run row, batch or log line.
  - `SchedulerDrainAllSurvivesBrokenTenant`: `DrainAll` with the second test tenant unmigrated for 025 (or its database renamed in the registry) still starts the run for tenant A.
- [ ] **Step 2: Run** filter — Expected: FAIL (type missing).
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** filter `MonthlyReminderTests` — Expected: all pass, `leftover=0`.
- [ ] **Step 5: Commit** `feat(reminders): hosted monthly reminder scheduler`.

### Task 4: Screens, handoff and full suite

**Files:**
- Modify: `frontend/src/app/features/automation/automation.service.ts` (GET/PUT `/api/settings/monthly-reminders`, types mirroring the contracts)
- Create: `frontend/src/app/features/settings/monthly-reminders-dialog.component.ts`
- Modify: `frontend/src/app/features/settings/settings.component.ts` (card "Monthly reminders")
- Modify: `frontend/src/app/features/automation/automation-log.component.ts` (KINDS `{ value: 'reminder', label: 'Reminders' }`)
- Create: `docs/modules/M25-monthly-reminders-handoff.md`
- Modify: `PROGRESS.md` ("# Latest: M25", M24 becomes "# Previous:")

**Interfaces:**
- Consumes: Task 1 settings view/update JSON (camelCase).

Card text: On → "On — day {day} at {time}, template {title}"; Off → "Off"; "Last run: {Month yyyy} — {sent} sent, {skipped} skipped, {failed} failed" or "Last run: {Month yyyy} — blocked: {message}"; "Next run: {d MMMM yyyy HH:mm}". Dialog: checkbox "Send monthly balance reminders", day select 1–28, time input, SMS template select (existing SMS templates list used by the M19 screen), help line from Global Constraints, Save/Cancel; 409 shows the standard "changed by someone else" message.

- [ ] **Step 1:** Implement the service, dialog, card and log kind.
- [ ] **Step 2: Run** `npx tsc -p tsconfig.app.json --noEmit --noUnusedLocals --noUnusedParameters` and `npm run build -- --configuration development` — Expected: clean / build OK.
- [ ] **Step 3: Browser QA** (stubbed API, `serve.mjs` on 4399): open Settings, edit Monthly reminders, PUT body has `enabled/day/time/templateId/version`, card shows On + next run, no document scroll, no console errors; read the screenshot.
- [ ] **Step 4: Write** the M25 handoff (what to test, deploy order: apply 025 before deploying the API; Development applies it on start) and update PROGRESS.md.
- [ ] **Step 5: Run** the full backend suite — Expected: all pass (previous 305 + new), `leftover=0`.
- [ ] **Step 6: Commit** `feat(reminders): monthly reminders settings screen and M25 handoff`.
