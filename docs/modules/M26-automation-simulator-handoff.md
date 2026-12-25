# M26 Automation simulator — handoff (25 December 2026)

Design: `docs/superpowers/specs/2026-12-25-automation-simulator-design.md`. Plan: `docs/superpowers/plans/2026-12-25-automation-simulator.md`.

## What changed

New **Settings › Automation simulator** screen. Admin only: ordinary users see no menu item and get 403 from the API. It has three tabs.

### Payment (every company)

Enter a made-up M-Pesa payment:
- mode: the company's own, Paybill or Buy Goods;
- amount, phone, payer name, the account typed, and the date and time paid (EAT);
- or **Fill from customer** to copy a customer's phone, M-Pesa name and system account number.

Then press **Preview**. The server runs the **real** intake and matching code inside a database transaction, reads back what it wrote, and **undoes everything**. The screen shows:
1. **Received** — the intake log line, or why the payment was not recorded.
2. **Matched** — the customer and the reason (system account number, ID number, phone, M-Pesa name), or why not: no match, N candidates (listed), auto matching off, no billing this year, and so on.
3. **Posted** — the month it clears and what the customer owed before and after.
4. **Acknowledgement** — the receipt or Buy Goods thank-you SMS: the number and the full text, or why it would not be sent.
5. The exact **automation log lines**.

The banner says "Preview — nothing was saved or sent." Nothing is kept: no payment, no posted month, no SMS, no log line, no audit row, no changed setting.

Two "pretend" options let you check a company before switching automation on: "As if auto matching were on" and "As if payment receipts were on". They apply inside the preview only.

**Pull now** asks Safaricom for payments straight away instead of waiting up to 5 minutes. It only brings in real payments, so it is allowed on every company.

### Reminders (every company)

Shows who this month's automatic balance reminder would go to, and the message text. It also shows who would be skipped and why, grouped, with the first 200 rows. It uses the saved template, or one you pick for the preview. When monthly reminders are off it still shows the list, labelled "Monthly reminders are off — this is what would be sent if switched on". Nothing is written.

### Real test run (test databases only)

This tab appears only when both are true:
- the server setting `Simulator:RealRun` is on: on by default in Development, off elsewhere, and never available in Production;
- the company's database name is listed in `Simulator:RealRunDatabases`, which is **empty by default**.

Otherwise the tab is hidden and the API answers "Real test runs are only allowed on test databases.".

On the tab:
- **Send test payment** puts a made-up payment (code `SIM` + 7 letters/digits) into the inbox exactly as an M-Pesa callback does.
  - The normal background jobs process it with the company's real settings.
  - The screen shows the log lines as they arrive, polling every 2 seconds for up to 2 minutes.
  - The receipt SMS **really goes out**.
  - Remove the payment afterwards with Reverse on Billing › Payments. If it stayed unmatched, delete it on M-Pesa › Payments.
- **Run reminders now** starts this month's automatic reminder run straight away, ignoring the set day and time.
  - It still respects on/off and runs only once a month.
  - It **really sends** to every customer who owes in that database. A confirmation dialog shows how many.
  - Both actions write an audit event (SimulatedPayment, SimulatedReminderRun).

No migration: no database change.

## Before you test

To use the real test run, add your test database to `appsettings.Development.json` (an example; use your own test database name):

```json
"Simulator": { "RealRunDatabases": [ "CristoreServicesManagement_Test" ] }
```

**Do not list universal, KijaniWaste or any live company.** The Development API is connected to live KijaniWaste: listing it would put test payments in its books and send real SMS to its customers.

Restart the Development API after changing the setting. This also applies pending migrations 023–025.

## Checklist

1. As Admin, open **Settings › Automation simulator**. An ordinary user does not see it.
2. Payment tab:
   - Fill from a customer who has a system account number, amount 100, then **Preview**: all four steps done, the month cleared, the receipt text shown.
   - Check on M-Pesa › Payments, Billing and the Automation log that nothing was added.
3. Type an account nobody has and a phone nobody has: Matched is skipped with "No match", and no receipt.
4. On a company with auto matching off: Preview gives "Auto matching is off". Tick "As if auto matching were on" and preview again: it matches. In Company settings, auto matching is still off.
5. Mode **Buy Goods**, with a customer's saved M-Pesa name: matched "by M-Pesa name"; the receipt goes to the phone that paid.
6. **Pull now**: "Pull requested: N new payments".
7. Reminders tab: the counts, skip reasons and messages match the customers who owe.
8. Only on a listed test database: send a test payment and watch the lines arrive, then Reverse it. Run reminders now twice: the second time says "This month's reminders already ran."
9. Throughout: no page scroll; scrolling stays inside the panels.

## Tests

`AutomationSimulatorTests` (9) and `AutomationSimulatorRunTests` (8); full suite 342/342:
- the preview leaves nothing behind, even when the rehearsal fails half way;
- for the same payment, the preview gives the same customer, month, log line and receipt text as the real job, for every Paybill and Buy Goods case, two candidates, and no match;
- "pretend" settings stay inside the preview;
- Admin only, and input validation;
- the reminder preview writes nothing, and works with no saved template;
- real runs are refused off the allowlist (database name matched case-insensitively), work on a listed database, and are not mapped by default;
- Run reminders now queues only once a month, and does nothing when off;
- Pull now is Admin only;
- final review fixes: the preview takes the billing lock before touching settings (so it cannot deadlock a real payment being matched), and shows only its own log lines and SMS.

The existing M22/M24/M25 tests pass unchanged after splitting intake and matching so the simulator can share their transaction.
