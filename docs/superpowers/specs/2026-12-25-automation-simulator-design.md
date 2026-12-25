# Automation simulator — design (25 December 2026)

## Intent

The owner wants to try the automatic jobs without waiting for a real customer to pay or for the reminder day:

- auto-allocation of M-Pesa payments that arrive by callback or pull, for both Paybill and Buy Goods;
- the payment acknowledgement (receipt) SMS;
- the other automatic jobs: monthly balance reminders and the pull.

There are two uses:
- **check a company's settings and data before switching automation on for it**, safely on live companies;
- **test the whole chain end to end** on a test database.

Today the only way to test is to post a made-up payment to the callback link with a command-line tool (M22 handoff).

## Decisions (owner)

- **Both**: a preview that saves and sends nothing, on every company, plus a real test run.
- The preview is built by **rehearse and undo** (approach 1 below).
- P&L "Income" will be money received (recorded here for the next design; not part of this work).

## Approaches

1. **Rehearse and undo (chosen).** Run the real intake and matching code inside one database transaction. Read back what it wrote (log lines, posted month, queued receipt with its text and number), then roll the transaction back. The preview can never disagree with the real jobs, because it is the same code. Cost: for milliseconds it holds the same billing lock a real payment holds, and the intake/matching code must be rearranged so its steps can share an outer transaction.
2. **Separate explain-only code.** Reads only, never locks, but it is a second copy of the matching rules that can drift from the real ones. Dropped.
3. **Real run only.** Proves the chain but cannot be used on live companies. Kept only as the second half of "Both".

## Goals

1. **Payment preview (every company, Admin only).** Enter a payment and see, step by step, what the automatic jobs would do with it. Nothing is kept or sent.
2. **Reminder preview (every company, Admin only).** See who would get this month's balance reminder and the text, and who is skipped and why.
3. **Real test run (test databases only, Admin only).** Send a made-up payment through the real path, and watch the log lines as they arrive. Also "Run reminders now", which ignores the set day.
4. **Pull now (every company, Admin only).** Ask Safaricom straight away instead of waiting up to 5 minutes. This only brings in real payments, so it is safe anywhere.

## Non-goals and anti-goals

- No new matching, receipt or reminder rules. The simulator shows the existing M22/M24/M25 behaviour, never a variation of it.
- Family Bank and Equity Bank payload simulation is out of scope. They feed the same matching step; the payment preview covers that step.
- **Anti-goal:** a preview that leaves anything behind. That includes a payment, a posted month, a queued SMS, a log line, an audit row or a changed setting. Any of these on a live company is a failure, even if the preview "worked".
- **Anti-goal:** a real test run reaching a live company (universal, KijaniWaste, or any company not explicitly listed as a test database).

## Constraints

- .NET 10 minimal API, Dapper, SQL Server 2014 (no STRING_AGG, no CREATE OR ALTER). Angular 22 zoneless signals, Tailwind 4.
- Database: no migration is expected. If one turns out to be needed, it is a new numbered additive script.
- One URL, one database per tenant; the tenant comes from the session as everywhere else.
- UI rules: top menu and module cards, modal forms, no outside-click dismissal, no page/document scroll.
- Times are shown in EAT. Sample/test data uses made-up names and numbers.
- The Development API is connected to the live KijaniWaste database. "Development environment" alone is therefore **not** a safe gate for the real test run (see Real test run).

## Where it lives

- A new **Automation simulator** screen, reached from the Settings area next to Automation log (`/automation-simulator`).
- Admin only (`adminGuard`, and the server checks Admin), like the Dashboard.
- Three tabs inside the screen: **Payment**, **Reminders**, and **Real test run** (shown only when allowed).

## Payment preview

**Inputs**
- Mode: the company's own (Paybill or Buy Goods, from `tblMpesaApiAuth.IsPaybill`), switchable to the other for the preview.
- Amount (required, > 0).
- Phone.
- Payer name.
- Account typed (Paybill only; for example a system account number, an ID number or anything else).
- Payment date and time: default now (EAT).
- Optional **Fill from customer** picker: fills phone, M-Pesa name and system account number from an existing customer, so a likely match is one click away.
- Options, both default to the company's real settings:
  - "As if auto matching were on";
  - "As if payment receipts were on".

**What happens (server)**, all inside one transaction that is always rolled back:
1. Apply the chosen overrides (mode, auto matching, receipts) as UPDATEs to the settings rows.
2. Insert a `payment_inbox` row exactly as the C2B callback does, with transaction id `SIM` plus 7 random digits/letters, so it can never collide with a real M-Pesa code.
3. Run the real intake step for that row (ProcessOne's body: parse, store in `mpesa_details`, mark for matching, Buy Goods thanks rule, intake log line).
4. Run the real matching step for it (MatchOne's body: Decide, PostMatch, EnqueueReceipt, match log line).
5. Read back everything written since step 1:
   - automation log rows;
   - the `payment_receipt_queue` row(s): phone, message, kind, status and skip reason;
   - the regular payment created: customer, year, month(s), amount;
   - the customer's balance row before and after.
6. Roll back, and return the read-back as the preview result.

A rolled-back insert still uses up an identity value, so internal ids of `payment_inbox`, `mpesa_details` and the payment tables get gaps. These ids are not shown as business numbers; gap-free receipt and invoice numbers live in `document_counter` rows, which roll back. The receipt sender only sees committed rows, so nothing is sent. The billing lock is the normal one, so a preview waits behind a real payment, and the reverse, for milliseconds.

**Result shown**, as numbered steps, each marked done, skipped or not reached:
1. **Received:** the intake log line ("M-Pesa: KSh 150.00 from …"), or why not (for example "Already recorded" when the code exists).
2. **Matched:** the customer (account, name) and the reason ("system account number", "ID number", "phone", "M-Pesa name"). When it does not match: "No match", "N candidates" with the candidates listed, "Auto matching is off", "No 2026 billing" and so on.
3. **Posted:** the month cleared and the balance before and after.
4. **Acknowledgement:** the number it would go to, the full SMS text, and whether it is the receipt or the Buy Goods "thanks" message. Or the skip reason ("SMS is not allowed for this customer.", "Create an SMS template titled …").
5. **Log lines:** exactly the lines the automation log would get.

A banner states: "Preview — nothing was saved or sent."

**Errors**
- Invalid input gives 400 with a message, as on other screens.
- If anything throws during the rehearsal, the transaction is rolled back and the error is shown as the preview result.

## Reminder preview

- Uses the monthly reminder settings (template), with today as the run day.
- It calls the existing M19 `Preview` that `RunDue` itself uses. That code is read-only, so it is the same code without a rehearsal.
- Shows:
  - counts: will be queued, and skipped, with reasons grouped;
  - the first 200 rows: account, name, number, balance and message text, or the skip reason;
  - the template used.
- If monthly reminders are off, it still previews (labelled "Monthly reminders are off — this is what would be sent if switched on"). If no template is chosen, it shows "Choose the SMS template for monthly reminders." and lets you pick one for the preview only.

## Real test run

**Allowed only when both are true**
- the API runs in the Development environment;
- the current company's database name is listed in the server config `Simulator:RealRunDatabases` (a list of names, empty by default).

Otherwise the endpoints are not mapped (outside Development) or return 403 with "Real test runs are only allowed on test databases.". The tab is hidden. Live companies are therefore never touched unless someone deliberately lists them.

**Payment**
- The same inputs as the preview, without the overrides: the company's real settings apply.
- The server inserts a `payment_inbox` row exactly as the callback does (transaction id `SIM…`) and commits. It wakes the intake queue, and the normal background jobs do the rest.
- The screen polls the automation log for that reference every 2 seconds for up to 2 minutes, and shows the lines as they arrive (received, matched, receipt sent or failed).
- The receipt SMS really goes out through the company's SMS settings, to the phone entered or the matched customer's phone (M24 rules). A warning above the button says so.
- **Undo:** the screen links to the payment on Billing › Payments, where the existing **Reverse** removes it. An unmatched test payment can be deleted on the M-Pesa screen.

**Run reminders now**
- Starts this month's automatic reminder run immediately, ignoring the set day and time but respecting the on/off setting and the once-a-month rule.
- Real SMS go to every customer who owes in that test database. A confirmation dialog says how many.
- If this month already ran, it says so and does nothing. The simulator does not reset the once-a-month record.

## Pull now

A button on the Payment tab (every company) wakes the pull straight away. It shows "Pull requested", and new payments appear in the automation log as usual.

## API (my calls)

- `POST /api/automation/simulate/payment`: preview. Admin. Body: mode?, amount, phone?, name?, account?, paidAt?, asIfAutoMatch, asIfReceipts. Returns the steps.
- `GET /api/automation/simulate/reminders?templateId=`: preview. Admin.
- `POST /api/automation/pull-now`: Admin.
- `GET /api/automation/simulate/real-run`: whether the real run is allowed here, Admin. Real-run endpoints `POST …/real-run/payment` and `POST …/real-run/reminders` are mapped only in Development and also check the allowlist.
- Preview calls do not write the audit table (they leave nothing behind). Real-run calls write an audit event ("SimulatedPayment", "SimulatedReminderRun") because they change data.

## Calls I made (owner can overrule)

- Admin only, not a permission: the simulator can rehearse any customer's money, and Admin already sees everything.
- The real-run gate is a config allowlist of database names, because the Development API is connected to live KijaniWaste.
- Overrides (mode, auto matching, receipts) exist only in the preview, never in the real run.
- The reminder preview reuses the read-only Preview instead of a rehearsal: same code, no lock.
- "Pull now" is not gated, because it only fetches real payments early.
- Family/Equity payload simulation is left out.

## Left to the builder

- How to split ProcessOne and MatchOne so the rehearsal can call their bodies with an outer transaction, without changing their behaviour. The existing M22/M24 tests must stay green unchanged.
- Exact layout of the steps panel, within UI rules.
- Polling details for the real run.

## Tests that prove it (minimum)

- Preview leaves nothing behind: row counts of `payment_inbox`, `mpesa_details`, regular payments, `payment_receipt_queue`, automation log, audit, `company_details` and `tblMpesaApiAuth` are identical before and after, including when the rehearsal throws.
- Preview agrees with the real job: for the same inputs, the preview's matched customer, month and receipt text equal what a real callback plus matching produces in a fresh isolated database (Paybill by system account number, by ID number, by phone; Buy Goods by name, by phone; 2 candidates; no match).
- Overrides apply only inside the preview (settings unchanged afterwards).
- Real run: 403 on a database not in the allowlist; works on one in it; an unmapped endpoint outside Development.
- Admin only: a user with every permission but not Admin gets 403.
