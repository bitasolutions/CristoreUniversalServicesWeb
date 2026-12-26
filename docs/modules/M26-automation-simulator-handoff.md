# M26 Automation simulator — handoff (25 December 2026)

Design: `docs/superpowers/specs/2026-12-25-automation-simulator-design.md`. Plan: `docs/superpowers/plans/2026-12-25-automation-simulator.md`.

## What changed

New **Settings › Automation simulator** screen. Admin only: ordinary users see no menu item and get 403 from the API. It has four tabs.

**Development only (26 December 2026).** The simulator exists only when the API runs in Development (`Simulator:Enabled`, default on in Development, forced off in Production). Elsewhere none of its endpoints are mapped, the menu item is hidden and the screen says "The automation simulator is available only in Development."

### Save for real (any company in Development; added 26 December 2026)

Simulated payments now act as truly paid, so the rest of the system (M-Pesa payments, billing, receipts, reports, dashboard) can be tested with them:
- **Random scenarios › Save for real**: tick it, enter **Send SMS to**, press **Save 5 random for real** and confirm. The 5 cases are saved as real inbox payments (codes `SIM…`) using the company's own Paybill / Buy Goods setting and its real settings (the Mode and "As if" ticks are hidden and ignored). A table follows each one every 2 seconds for up to 2 minutes: stage (waiting / matched / unmatched / failed / undone), the account and month it was posted to, the SMS status and number, and the last log line.
- **Real test run** tab: now shown in every Development company; **Send SMS to** is required.
- **Every SMS for a simulated payment goes to the number entered**, never to the customer (receipt and thank-you alike).
- **Undo simulated payments** (both tabs, confirm): reverses each matched simulated payment, deletes the M-Pesa row, and marks it undone; ones still being processed are counted as pending (try again); failures are listed with the reason.
- Each simulated payment is recorded in the new table `dbo.simulated_payment` (migration **027_simulated_payments.sql**) and audited (SimulatedPayment, with the SMS number and case).
- **Run reminders now** still appears only for databases listed in `Simulator:RealRunDatabases`, because it really texts every customer who owes.

### Random scenarios (every company; added 26 December 2026, the first tab)

Choose **Paybill** or **Buy Goods** (and the two "as if switched on" ticks, on by default), then **Run 5 random**. The server picks random active customers billed this year, preferring those who owe, and rehearses one payment each:
1. **Exact** — what they owe now (1,000 if they owe nothing).
2. **More** — what they owe + 500.
3. **Less** — half of what they owe.
4. **Another way** — Paybill with no account typed (only the phone can match); Buy Goods with the phone and a name nobody saved.
5. **No match** — an unknown account, a phone no customer has, name "SIM UNKNOWN PAYER".

Cases 1–3 type the system account number for Paybill (ID number if none) and send the saved M-Pesa name for Buy Goods. Each payment goes through the same preview as the Payment tab, in its own transaction that is always undone: nothing is saved or sent. The table shows case, customer, amount paid, matched (yes/no and why), month, owed before → after, and the SMS. Click a row for the full steps. Each press picks new customers; with too few customers some cases are left out and a note says so.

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

### Real test run (originally test databases only; see Save for real above for the 26 December change)

Since 26 December the tab is shown in every company while in Development, and the receipt goes to the Send SMS to number. Only **Run reminders now** still needs the database listed in `Simulator:RealRunDatabases` (empty by default); otherwise it is hidden and the API answers "Run reminders now is only allowed on test databases.".

On the tab:
- **Send test payment** puts a made-up payment (code `SIM` + 7 letters/digits) into the inbox exactly as an M-Pesa callback does.
  - The normal background jobs process it with the company's real settings.
  - The screen shows the log lines as they arrive, polling every 2 seconds for up to 2 minutes.
  - The receipt SMS **really goes out**, to the Send SMS to number.
  - Remove it afterwards with **Undo simulated payments**.
- **Run reminders now** starts this month's automatic reminder run straight away, ignoring the set day and time.
  - It still respects on/off and runs only once a month.
  - It **really sends** to every customer who owes in that database. A confirmation dialog shows how many.
  - Both actions write an audit event (SimulatedPayment, SimulatedReminderRun).

Migration: **027_simulated_payments.sql** (26 December; applied by the Development API on restart).

## Before you test

Save for real needs no setting. To use **Run reminders now**, add your test database to `appsettings.Development.json` (an example; use your own test database name):

```json
"Simulator": { "RealRunDatabases": [ "CristoreServicesManagement_Test" ] }
```

**Do not list universal, KijaniWaste or any live company.** Listing it would let Run reminders now text its real customers.

**Save for real works on KijaniWaste too (owner ruling, 26 December):** its payments go into the live books until you press Undo simulated payments, and every SMS goes to the number you enter.

Restart the Development API after changing the setting. This also applies pending migrations 023–025.

## Checklist

1. As Admin, open **Settings › Automation simulator**. An ordinary user does not see it. It opens on **Random scenarios**.
   - Paybill, **Run 5 random**: five rows. Exact clears to 0 (or less), More goes into credit, Less leaves a balance, No match is "no · No match". Press again: different customers.
   - Buy Goods, **Run 5 random**: cases 1–3 match by M-Pesa name or phone; Another way matches by phone only (or shows candidates if the phone is shared).
   - Check M-Pesa › Payments and the Automation log: nothing was added.
2. Payment tab:
   - Fill from a customer who has a system account number, amount 100, then **Preview**: all four steps done, the month cleared, the receipt text shown.
   - Check on M-Pesa › Payments, Billing and the Automation log that nothing was added.
3. Type an account nobody has and a phone nobody has: Matched is skipped with "No match", and no receipt.
4. On a company with auto matching off: Preview gives "Auto matching is off". Tick "As if auto matching were on" and preview again: it matches. In Company settings, auto matching is still off.
5. Mode **Buy Goods**, with a customer's saved M-Pesa name: matched "by M-Pesa name"; the receipt goes to the phone that paid.
6. **Pull now**: "Pull requested: N new payments".
7. Reminders tab: the counts, skip reasons and messages match the customers who owe.
8. Only on a listed test database: send a test payment and watch the lines arrive, then Reverse it. Run reminders now twice: the second time says "This month's reminders already ran."
9. Random scenarios › **Save for real**: enter your own number, save, confirm. Watch the stages change; matched rows show the account and month and "sent to" your number. Check M-Pesa › Payments, Billing › Payments and a report. Then **Undo simulated payments**: "Undone: N"; the rows show undone and the payments are gone.
10. Real test run tab: Send test payment without a number is refused ("Enter the number to send the SMS to."); with one, the receipt reaches that number.
11. Throughout: no page scroll; scrolling stays inside the panels.

## Tests

`AutomationSimulatorTests` (9), `AutomationSimulatorRunTests` (8) and `SimulatorScenarioTests` (5, random scenarios: amounts and typed accounts per case, an unknown phone for No match, nothing saved, mode required, Admin only):
- the preview leaves nothing behind, even when the rehearsal fails half way;
- for the same payment, the preview gives the same customer, month, log line and receipt text as the real job, for every Paybill and Buy Goods case, two candidates, and no match;
- "pretend" settings stay inside the preview;
- Admin only, and input validation;
- the reminder preview writes nothing, and works with no saved template;
- real runs are refused off the allowlist (database name matched case-insensitively), work on a listed database, and are not mapped by default;
- Run reminders now queues only once a month, and does nothing when off;
- Pull now is Admin only;
- `SimulatorRealSaveTests` (4): the receipt goes to the entered number, a number is required, 5 real scenarios are queued and their status reported, Undo reverses and deletes; nothing is mapped when the simulator is off;
- final review fixes: the preview takes the billing lock before touching settings (so it cannot deadlock a real payment being matched), and shows only its own log lines and SMS.

The existing M22/M24/M25 tests pass unchanged after splitting intake and matching so the simulator can share their transaction.
