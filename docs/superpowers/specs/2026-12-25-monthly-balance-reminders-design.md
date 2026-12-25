# Monthly balance reminders (M-Pesa automation part E) — design

Date: 25 December 2026. Status: approved by the owner ("approved, write it up and plan it"), plus the instruction
"Kindly queue the messages to work in the background. We might need some hosted services to do this job."
Builds on part E of `2026-12-24-mpesa-automation-design.md`.

## Intent

Today a user sends balance reminders by hand on the SMS reminders screen (M19): they pick a template, preview and
confirm, and the server sends the confirmed list in the background. The owner wants the same reminder to go out by
itself once a month, on a day the company chooses, to everyone who owes, without anyone opening the screen. Every
automatic action must leave a trace in the automation log: who, when, and what happened.

## Goals

- Settings: **Monthly balance reminders** On/Off, **day of month** 1–28, **time** (default 09:00 EAT) and the **SMS
  template** to use.
- A hosted service starts the run on that day at or after that time, **once per company per month**. A missed moment
  (API stopped, server down) catches up later **in the same month**, never in the next.
- Recipients are chosen the M19 way: active customer, SMS allowed, valid non-duplicate Kenyan mobile, one current-year
  billing row, balance > 0.
- Messages are **queued** and sent **in the background** by the existing M19 queue and dispatcher via the SMS API.
- Automation log (kind `reminder`, shown as "Reminders"): one line per customer (sent / skipped with reason / failed)
  and one summary line per run, e.g. "March 2033: 120 sent, 15 skipped, 1 failed".
- The settings card shows the last run and the next run.

## Non-goals

- WhatsApp (owner: "start with SMS, we will add and configure WhatsApp later").
- More than one schedule per company, weekly schedules, per-estate schedules.
- A "run now" button (the M19 screen already sends by hand).
- Reminders for past years.

## Anti-goals (failure even if it "works")

- A customer receiving the same monthly reminder twice (two API instances, a restart mid-run, a re-save of settings).
- A surprise send: switching the setting on, or moving the day, must not fire a backlog immediately.
- One tenant's run, settings or SMS gateway touching another tenant.
- A reminder quoting a balance that changed (a payment arrived) between queueing and sending.
- A broken tenant (offline, unmigrated) stopping the scheduler for the others.

## Constraints

- SQL Server 2014; migration **025**, additive and guarded; no edits to applied scripts. Development API applies it on
  start; production and Worker do not.
- Separate database per tenant; background work runs per tenant in its own DI scope resolved by tenant id
  (`ITenantContextResolver.ResolveByIdAsync`), as `SmsReminderQueue`, `PaymentInboxQueue` and `ReceiptQueue` do.
- Business dates and times are EAT (`BusinessTime`), quoted in EAT.
- The runtime login has no DELETE on reminder tables; grants are column-scoped where M19 did so.
- `app.AuditEvents.ActorId` references `app.Users`, so automatic actions write the automation log, not the audit.
- Background services are switched off in the Testing environment by a config flag; tests drive them directly.

## Approaches considered

1. **Reuse M19 batches (chosen).** The scheduler builds an ordinary `sms_reminder_batch` (marked automatic) through
   the same preview rules and inserts its items; `SmsReminderQueue` sends it with the same durable claim, re-check
   and gateway code. One sending path, one set of eligibility rules, and the batch is visible in M19 history to Admin.
   Cost: small changes inside `SqlSmsReminderStore` (an automatic flag, log lines when the flag is set).
2. **A separate queue table and sender**, like the receipt queue. Independent, but duplicates M19's eligibility,
   re-check-before-send and gateway outcome handling — two places to keep in step.
3. **Send synchronously inside the scheduler.** Simplest, but holds a run in one long loop, gives no durable claim per
   recipient, and goes against the owner's "queue the messages to work in the background".

## Decided design

### Settings (migration 025, `dbo.company_details`)

| Column | Type | Default | Meaning |
|---|---|---|---|
| `ReminderEnabled` | bit NOT NULL | 0 | On/Off |
| `ReminderDay` | tinyint NULL | NULL (1 when first saved) | 1–28 |
| `ReminderTime` | char(5) NULL | NULL ("09:00") | HH:mm EAT, 00:00–23:59 |
| `ReminderTemplateId` | int NULL | NULL | `dbo.TblSms.id`, `templatetype='Sms'` |
| `ReminderSinceUtc` | datetime2 NULL | NULL | last time the setting was switched on or its day/time changed |

API: `GET /api/settings/monthly-reminders` (`settings.read`) and `PUT` (`settings.write`) with an optimistic
`Version`, like the payment-link settings. The view also returns the template title, the last run summary and the
next run moment (EAT). Saving On requires a template that still exists. Saving writes the audit event
`MonthlyRemindersSaved` (a real user does this).

### Off means nothing happens (as with auto matching)

The setting is per company (per tenant database) and is **Off by default**, also for every existing and future
tenant after migration 025. The scheduler reads it first for each tenant on every pass:

- **Off**: nothing is done for that tenant: no run row, no list, no SMS and no log line. A tenant that never
  switches it on is never touched beyond that one settings read.
- **Switched off while a month's list is still sending**: the remaining automatic recipients are not sent. At their
  turn the sender marks each `Skipped` "Monthly reminders are switched off." and writes a `skipped` log line, the way
  auto matching skips a waiting payment with "Auto matching is off". The run then finishes with its summary.
- Switching it back on the same month does not resend: that month's run already exists.
- The setting has no effect on lists sent by hand on the SMS reminders screen.

### No surprise sends

This month's scheduled moment = day `ReminderDay` at `ReminderTime` EAT. A run for the month starts only when
`now ≥ scheduled moment` **and** `scheduled moment ≥ ReminderSinceUtc`. So switching on (or moving the day) after this
month's moment means the first run is next month; a moment that was missed while the setting was already on still
catches up later the same month.

### Run record (migration 025)

`dbo.monthly_reminder_run(id int IDENTITY PK, [year] int, [month] tinyint, status varchar(10) CHECK
('sending','done','blocked'), batchid uniqueidentifier NULL, startedutc datetime2, attemptdate date, finishedutc
datetime2 NULL, queued int, skipped int, sent int NULL, failed int NULL, message nvarchar(200) NULL,
UNIQUE([year],[month]))`. Runtime: SELECT, INSERT, UPDATE.

The unique key plus the billing lock is what makes "once per month" hold across restarts and several API instances.

- **Blocked** (SMS API not configured, mobile-app gateway selected, template gone): the row is written with status
  `blocked`, one `failed` log line with the reason, and retried **once per EAT day** (`attemptdate`) until the month
  ends. A retry that succeeds turns the row into `sending`.
- **No one owes**: the run is written as `done` with 0 queued and a summary line.

### Building the run

`IMonthlyReminderStore.RunDue(CancellationToken) → MonthlyRunOutcome` (one tenant, already bound):

1. Read the settings; return "not due" unless on and due per the rule above.
2. Serializable transaction, `BillingLock.Take`, check/insert the month's run row.
3. Candidates = current-year `dbo.balance` rows whose customer is Active and whose balance (the M19 `MonthlyCte`) is
   > 0. Customers who do not owe are not listed and get no log line.
4. Reuse the M19 preview (`Preview(c, tx, input, config, ct)` with row selection and the saved template) to get each
   candidate's mobile, message, eligibility reason and version.
5. Insert an `sms_reminder_batch` with `actorid = 0`, the new column `automatic = 1`, the same expiry rule (end of the
   EAT business day), and its items: eligible → `Pending`, ineligible → `Skipped` with the M19 reason.
6. Write one automation-log line per skipped item (`skipped`, the reason), commit, and return "started" so the caller
   wakes `SmsReminderQueue`.

`sms_reminder_replace` only removes the calling user's own lists, so automatic batches (actor 0) are kept as history.

### Sending

Unchanged M19 path: `SmsReminderQueue.DrainTenant → QueuedBatches → DispatchNext`. Each recipient is claimed
durably, re-checked against the current preview (so a customer who paid since queueing is `Blocked`, "Recipient,
template, balance or settings changed…"), then sent. **New:** when the batch is automatic, `Dispatch` writes one
automation-log line per recipient: Accepted → `done` "Monthly reminder sent (KSh {balance})"; Blocked/Rejected/
Unknown → `failed` with the M19 description. Items still pending at the end of the business day become Blocked
("This batch expired…") and are logged the same way; there is no next-day send.

### Finishing

`IMonthlyReminderStore.FinishRuns(CancellationToken)`: a `sending` run whose batch has no `Pending` or `Dispatching`
items (or whose batch expired) is set to `done` with counts and writes the summary log line
"{Month} {year}: {sent} sent, {skipped} skipped, {failed} failed" (status `done`).

### Hosted services

- New `MonthlyReminderScheduler` (singleton) with `DrainAll` over `ITenantRegistry.ListActiveAsync` and
  `DrainTenant(Guid)` in a tenant scope: `FinishRuns`, then `RunDue`; on "started" it calls `SmsReminderQueue.Wake()`.
  Failures are logged once per outage per tenant, like `SmsReminderQueue`.
- New `MonthlyReminderDispatcher : BackgroundService` polling every **5 minutes** (first pass at start-up).
- The hosted service runs for every active tenant, but only acts for tenants whose setting is On (see "Off means
  nothing happens").
  Registered when `MonthlyReminders:BackgroundScheduling` is true (default: not Testing).
- The existing `SmsReminderDispatcher` sends the queued items (15 s poll, woken on start).

### Screens

- **Settings card "Monthly reminders"**: "On — day 5 at 09:00, template BALANCE" / "Off"; "Last run: March 2033 —
  120 sent, 15 skipped, 1 failed" (or "blocked: …"); "Next run: 5 April 2033 09:00". The edit dialog has the
  checkbox, day (1–28), time, template picker (SMS templates) and a help line: "Turning this on, or changing the day,
  starts from the next scheduled day; it does not send for a day that has already passed."
- **Automation log**: new kind `reminder` "Reminders".
- **SMS reminders history (M19)**: automatic lists appear for Admin like any other list; the title shows the template.

## Calls I made (owner may override)

- Day limited to 1–28 so every month has it.
- `ReminderSinceUtc` rule against surprise sends (see above).
- Blocked runs retry once a day for the rest of the month rather than giving up for the month.
- Recipients exclude customers who do not owe before building the list, so the log is not filled with "no longer
  owes" lines.
- Items not sent by the end of the business day are not sent the next day (balances change; matches M19 expiry).
- Poll every 5 minutes; a run therefore starts within about 5 minutes of the set time.
- Automatic batches use `actorid = 0` plus an explicit `automatic` column, and are never auto-deleted.

## Left to the builder

- Exact names of records and DTOs, and the shape of the settings view.
- Whether the run-building SQL lives in `SqlSmsReminderStore` (partial class) or a new store sharing its preview.
- Wording of help text within the meaning above.
