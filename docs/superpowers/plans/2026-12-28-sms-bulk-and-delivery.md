# SMS bulk sending and delivery status Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Reminder lists with more than 10 waiting messages go out through the provider's `sendbulk`; every accepted message keeps its provider id, and a background check fills in delivery status shown on the Last send list.

**Architecture:** `ISmsApiSender` gains `SendBulk` and `Delivery`; `SqlSmsReminderStore` gains a bulk dispatch (claim up to 1000, one preview re-check, one HTTP call, map answers by `clientsmsid` = item id) and a delivery checker; `SmsReminderQueue.DrainTenant` picks bulk when more than 10 are pending and runs the checker each pass. Migration 029 adds the columns.

**Tech Stack:** .NET 10 minimal API, Dapper, SQL Server 2014, xUnit internal SQL tests, Angular 22 signals.

**Spec:** docs/superpowers/specs/2026-12-28-sms-bulk-and-delivery-design.md

## Global Constraints

- Bulk only when the list has **more than 10** Pending recipients; at most **1000** per request.
- Claim before HTTP (state `Dispatching`, committed); a claimed row is never resent; no automatic retries.
- Never put the API key in logs, responses, audit details or exceptions.
- Endpoints use the saved API address's scheme + host: `/api/services/sendbulk`, `/api/services/getdlr`.
- Delivery checks: first at 2 min after `finishedutc`, then 10 min, 30 min, 2 h, 6 h, 12 h after the previous check; none after 26 h; final = `DeliveredToTerminal`, `AbsentSubscriber`, `DeliveryImpossible`, `SenderName Blacklisted`; max 200 checks per tenant per pass.
- Database change only as new numbered additive migration `database/universal/029_sms_delivery.sql`.
- Times shown to users in EAT.

## Review Focus

- A bulk answer missing a recipient's `clientsmsid` → that recipient is Unknown, the others keep their own outcome (Task 1 test).
- A recipient whose balance changed after preview is Blocked and left out of the bulk payload, not sent (Task 1 test).
- A bulk timeout leaves every claimed recipient Unknown and a second drain sends nothing (Task 1 test).
- getdlr answering 1008/1009 (no report yet) keeps the item Waiting and checks again later; a final status is never re-checked (Task 2 test).
- A tenant whose SMS settings are missing must not throw out of the checker every 15 s (Task 2 test: no settings → no HTTP, no exception).

---

### Task 1: Bulk sending and message ids

**Files:**
- Create: `database/universal/029_sms_delivery.sql`
- Modify: `src/CristoreServicesManagement.Application/ISmsReminders.cs` (SmsApiResult, ISmsApiSender, ISmsReminderStore)
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/SmsApiSender.cs`
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlSmsReminderStore.cs`
- Modify: `src/CristoreServicesManagement.Api/Messaging/SmsReminderQueue.cs`
- Modify: `tests/CristoreServicesManagement.Tests/AutomationLogTests.cs` (NoSms fake gains the new members)
- Test: `tests/CristoreServicesManagement.Tests/SmsBulkTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record SmsApiResult(string State, string Description, string Host, int SettingsId, string? MessageId = null);`
  - `public sealed record SmsBulkMessage(int ClientId, string Mobile, string Message);`
  - `ISmsApiSender.SendBulk(IReadOnlyList<SmsBulkMessage> messages, string? expectedVersion, CancellationToken ct) : Task<IReadOnlyDictionary<int, SmsApiResult>>` — one entry per ClientId; throws ArgumentException on configuration problems (like `Send`).
  - `ISmsReminderStore.PendingCount(Guid id, CancellationToken ct) : Task<int>`
  - `ISmsReminderStore.DispatchBulk(Guid id, int max, CancellationToken ct) : Task<int>` — recipients handled (0 when none pending).
  - `dbo.sms_reminder_item` columns `messageid varchar(50) NULL, delivery nvarchar(60) NULL, deliverytime nvarchar(30) NULL, dlrcheckedutc datetime2 NULL, dlrchecks int NOT NULL DEFAULT 0`; app_runtime `GRANT UPDATE` on those five; index `IX_sms_reminder_item_dlr(state, delivery, dlrcheckedutc)`.

- [ ] **Step 1: Write the failing tests** in `SmsBulkTests.cs` (own `Gateway : HttpMessageHandler` routing by path: records each request's path + body; `sendbulk` answers from a settable function; `sendsms` answers `{"responses":[{"response-code":200,"response-description":"Success","messageid":<n>}]}`). Setup as `SmsReminderTests.Start` but with N customers (`M13.Customer` + `M13.Row` each, smsallowed=1, distinct 07 numbers).
  - `MoreThanTenGoOutInOneBulkRequestWithMessageIds`: 12 rows, create list, `Drain` → exactly one request to `/api/services/sendbulk`, none to `sendsms`; body `count`=12, `smslist` has 12 entries each with `clientsmsid` = an item id, `pass_type`="plain", `apikey`="synthetic-reminder-key", `partnerID`="1234", `shortcode`="SENDER"; all items Accepted; `messageid` column equals the gateway's id for each `clientsmsid`; the batch JSON returned by the API does not contain the key.
  - `TenOrFewerUseSingleSendsAndKeepTheirMessageIds`: 10 rows → 10 `sendsms` requests, 0 `sendbulk`; each item's `messageid` saved.
  - `BulkAnswerIsMappedPerRecipient`: 12 rows; gateway answers 10 × 200, one with `response-code` 1003, one missing → states: 10 Accepted, 1 Rejected, 1 Unknown.
  - `WholeRequestErrorRejectsAllAndTimeoutLeavesUnknownNeverResent`: answer `{"response-code":1006,"response-description":"Invalid credentials"}` → all 12 Rejected; new list with timeout → all Unknown; second `Drain` makes no new request.
  - `ChangedRecipientIsBlockedAndLeftOutOfTheBulk`: 12 rows, after create change one row's balance (as `RecipientConsentTemplateOrSettingsChangesBlockBeforeHttp` does) → that item Blocked, bulk `count`=11.
  - `MigrationLetsRuntimeRecordDeliveryOnly`: as app_runtime (pattern of `RuntimeCannotRewriteSnapshotsOrDeleteHistoryButCanRecordOutcomes`) UPDATE of `delivery` succeeds, UPDATE of `message` fails.

- [ ] **Step 2: Run** `bash $S/t.sh "FullyQualifiedName~SmsBulkTests"` — Expected: build errors / FAIL (no bulk path, no columns).

- [ ] **Step 3: Implement**
  - Migration 029 (guarded `COL_LENGTH` adds, grants, index), SQL Server 2014 syntax.
  - `SmsApiSender.Send`: read `messageid` (string or number) from the first response into `MessageId`.
  - `SmsApiSender.SendBulk`: POST `{authority}/api/services/sendbulk` with the spec's body; outcome rules exactly as the spec's "Outcome per recipient (bulk)".
  - `SqlSmsReminderStore.DispatchBulk`: in one serializable transaction with `BillingLock.Take`, load the batch, take up to `max` Pending items `WITH(UPDLOCK,HOLDLOCK)`, apply the existing monthly-off / expiry rules, run **one** `Preview` over all their row/customer ids and block items whose version changed or are ineligible, mark the rest `Dispatching`, commit; call `SendBulk`; write each outcome (`state`, description wording as single send, `messageid`, `finishedutc`) `WHERE state='Dispatching'`; automatic lists write the same `LogReminder` lines as single send. Factor the per-item checks out of `Dispatch` so both paths share them.
  - Single `Dispatch` saves `result.MessageId`.
  - `SmsReminderQueue.DrainTenant`: per batch, `while` pending: if `PendingCount > 10` → `DispatchBulk(batch, 1000)` else `DispatchNext`.

- [ ] **Step 4: Run** `bash $S/t.sh "FullyQualifiedName~SmsBulkTests|FullyQualifiedName~SmsReminderTests|FullyQualifiedName~MonthlyReminderTests|FullyQualifiedName~AutomationLogTests"` — Expected: all pass, `leftover=0`.

- [ ] **Step 5: Commit** `feat(sms): send lists of more than 10 through sendbulk and keep message ids`.

### Task 2: Background delivery checks

**Files:**
- Modify: `ISmsReminders.cs`, `SmsApiSender.cs`, `SqlSmsReminderStore.cs`, `SmsReminderQueue.cs`, `AutomationLogTests.cs` (NoSms)
- Test: `tests/CristoreServicesManagement.Tests/SmsBulkTests.cs` (same file)

**Interfaces:**
- Consumes: Task 1 columns and `messageid`.
- Produces:
  - `public sealed record SmsDelivery(string? Description, string? Time);` — `Description` null = no report yet.
  - `ISmsApiSender.Delivery(string messageId, CancellationToken ct) : Task<SmsDelivery?>` — null when not configured / unreachable / unreadable (never throws for those).
  - `ISmsReminderStore.CheckDeliveries(int max, CancellationToken ct) : Task<int>` — checks made.
  - `SmsReminderQueue.DrainTenant` also calls `CheckDeliveries(200, ct)` after sending.

- [ ] **Step 1: Write the failing tests**
  - `DeliveryIsCheckedFromTwoMinutesAndStopsWhenFinal`: send 1 (single), clock +1 min → `CheckDeliveries` makes 0 getdlr calls; +3 min → 1 GET to `/api/services/getdlr` with `messageID` = saved id and `partnerID`=1234; answer `DeliveredToTerminal`, `delivery-time` "2026-08-29 11:15:32" → item `delivery`/`deliverytime` saved and visible in `GET /api/sms-reminders/batches/{id}` as `Delivery`/`DeliveryTime`; +1 day → no further call.
  - `NoReportYetIsCheckedAgainWithBackoffAndNotAfter26Hours`: answer `{"response-code":1008}` → `delivery` stays null, `dlrchecks`=1; +5 min → no call (next due at +10 min); +10 min → call; after +27 h → no call.
  - `SentToNetworkIsNotFinal`: answer `SentToNetwork` → saved, checked again at next interval.
  - `MissingSettingsMeansNoCallsAndNoError`: delete `tblsmssettings`, `CheckDeliveries` returns 0 without throwing.

- [ ] **Step 2: Run** `bash $S/t.sh "FullyQualifiedName~SmsBulkTests"` — Expected: the four new tests FAIL.

- [ ] **Step 3: Implement**
  - `SmsApiSender.Delivery`: GET `{authority}/api/services/getdlr?apikey=..&partnerID=..&messageID=..` (escaped); 200 + code 200 → description + time; code 1008/1009 → `new(null, null)`; otherwise null.
  - `CheckDeliveries`: select `TOP (@max)` Accepted items with `messageid`, non-final `delivery`, `finishedutc` > now−26 h, due by the schedule (`dlrchecks` 0 → finishedutc+2 min; 1 → dlrcheckedutc+10 min; 2 → +30 min; 3 → +2 h; 4 → +6 h; ≥5 → +12 h), oldest first; for each call `Delivery`; null → stop the pass (provider down); else `UPDATE delivery=ISNULL(@d,delivery), deliverytime=ISNULL(@t,deliverytime), dlrcheckedutc=@now, dlrchecks=dlrchecks+1`.
  - Contract `SmsReminderItem` gains `string? Delivery, string? DeliveryTime`; `ReadBatch` selects them.

- [ ] **Step 4: Run** the Task 1 step 4 command — Expected: all pass, `leftover=0`.

- [ ] **Step 5: Commit** `feat(sms): check delivery status in the background`.

### Task 3: Delivery column on the Last send list

**Files:**
- Modify: `frontend/src/app/features/messages/sms-reminders.service.ts` (ReminderItem `delivery: string | null; deliveryTime: string | null`)
- Modify: `frontend/src/app/features/messages/sms-reminders.component.html` / `.ts`

- [ ] **Step 1:** Add a "Delivery" column after Status: label from `deliveryLabel(item)` — `DeliveredToTerminal` → "Delivered", `AbsentSubscriber` → "Number not active", `DeliveryImpossible` → "Cannot deliver", `SenderName Blacklisted` → "Blocked our sender", `SentToNetwork` → "Sent to network", `Scheduled` → "Scheduled", `Unknown` → "Unknown (network)", null on Accepted → "Waiting", otherwise "-"; colour green for Delivered, red for the three failures, slate otherwise; `deliveryTime` under it (provider time, EAT). Keep polling the list while any Accepted item is "Waiting" and younger than 26 h, every 60 s (existing 3 s poll stays for Pending).
- [ ] **Step 2:** `npx tsc -p tsconfig.app.json --noEmit` and dev build — Expected: clean.
- [ ] **Step 3:** Browser check with stubbed API (Last send list with Delivered / Waiting / Number not active rows): labels, colours, no page scroll; screenshot read.
- [ ] **Step 4: Commit** `feat(sms): delivery column on the last send list`.

### Task 4: Docs and full suite

- [ ] Update `PROGRESS.md` (latest entry) and the API docs test expectations if `ApiDocumentation` lists endpoints (no new endpoint is expected).
- [ ] Full backend suite `bash $S/t.sh` — Expected: all pass, `leftover=0`.
- [ ] Commit `docs: SMS bulk and delivery status`.
