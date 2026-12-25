# M25 Monthly balance reminders — handoff (25 December 2026)

Part E of the M-Pesa automation design: `docs/superpowers/specs/2026-12-25-monthly-balance-reminders-design.md`.
Plan: `docs/superpowers/plans/2026-12-25-monthly-balance-reminders.md`.

## What changed

- **Settings › Company settings › Monthly reminders** (card and dialog): **Send monthly balance reminders** (off by
  default), **day of the month** 1–28, **time** (EAT, default 09:00) and the **SMS template**. The card shows the
  status, the last run ("March 2041 — 120 sent, 15 skipped, 1 failed", or "blocked: …") and the next run.
- **Only companies that switch it on.** A company with the setting off is never touched: no list, no SMS, no log line.
  This is the same rule as auto matching.
- **Background services.** A new scheduler checks every company every 5 minutes. On the set day, at or after the set
  time, it builds the month's list. The existing SMS reminder sender then sends it in the background via the SMS API.
  - Once per company per month, even with a restart or two servers.
  - A day missed while the setting was on (server down) is caught up later the same month, never in the next month.
  - Turning it on, or changing the day or time, after this month's day has passed starts next month. It never sends
    a backlog.
- **Who gets it:** active customers with a current-year billing row and a balance, SMS allowed, a valid mobile that no
  other listed customer shares. Customers who do not owe are not listed.
- **Fresh balances:** just before each message, the customer's balance is checked again. Anyone who paid since the
  list was built (even partly) is not messaged this month (logged as failed with the reason).
- **Switching off while a month's list is still sending** stops the rest: each one is logged as skipped,
  "Monthly reminders are switched off."
- **SMS not set up on the day** (no SMS API, mobile-app gateway selected, template deleted): the run is "blocked", one
  failed log line says why, and it is tried again once a day, at the set time, for the rest of the month.
- Messages not sent by the end of the reminder day are not sent the next day ("Not sent by the end of the reminder
  day.").
- **Automation log** filter: new kind **Reminders**. One line per customer (sent / skipped with reason / failed) and one
  summary line per month.
- **SMS reminders history (M19):** automatic lists appear for Admin like other lists. Lists sent by hand are not affected
  by the setting and write no automation-log lines.

## Before you test

1. **Migration**: tenant **025_monthly_reminders.sql**, additive and guarded. It adds:
   - `company_details.ReminderEnabled`, `ReminderDay`, `ReminderTime`, `ReminderTemplateId`, `ReminderSinceUtc`.
   - `sms_reminder_batch.automatic`.
   - `dbo.monthly_reminder_run` (one row per month).

   It applies on the next Development API restart. Deployed databases are not touched.

   **Deploy order for any other environment:** apply 025 to every tenant database **before** this build runs there.
   Without 025 the SMS reminders screen still works, but the monthly settings and scheduler fail for that tenant.
   Production never applies migrations by itself.
2. Settings › SMS: the SMS API must be complete (sender, key) and the mobile-app gateway not selected.
3. Messages › Message templates: an SMS template for the reminder, for example
   `Dear <Customer Name>, your balance is KSh <Bal>. Pay to <Paybill> account <SysAcc>. <Name>`.

## Checklist

1. Settings › Monthly reminders › Edit: tick **Send monthly balance reminders**, choose today's day of the month (days 29–31 cannot be chosen; test on another day), a time
   a few minutes from now and the template › Save. Because today's time has not passed yet, the card shows
   "Next run: today …". (A day already passed shows next month: that is the no-backlog rule.)
2. Within about 5 minutes of that time: customers who owe get the SMS. Automation log › Reminders shows one line per
   customer and, once all are sent, the summary line. The card shows the last run.
3. Save again the same day: nothing is sent twice.
4. Untick the setting: nothing more is sent. A list still sending stops, and the rest is logged as skipped.
5. A company that never ticks it: no reminders and no Reminders log lines.

## Tests

- `MonthlyReminderTests` 20:
  - rules and settings (4), switching off with a deleted template, the SMS reminders screen on a database without 025;
  - the run: queueing, sending and summary; twice at once; no backlog; before the time; paid after queueing; blocked
    then retried; missed month; nothing owed; manual lists; tenant switched off; switched off while sending;
  - the scheduler: starts a run, skips a tenant that is off, survives a broken tenant.
- Full suite: see PROGRESS.md.
