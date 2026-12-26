# Automation simulator: Development only, save for real, SMS redirect, undo — design (26 December 2026)

## Intent (owner)
1. The simulator must exist only in Development.
2. Simulated payments should act as truly paid so other areas (M-Pesa list, matching, billing, receipts, reports, P&L) can be tested end to end.
Owner decisions: real saving on **any company in Development** (KijaniWaste included); every SMS for a simulated payment goes to a
number the owner enters (the same number for all is fine). An **Undo simulated payments** button is part of the design.

## Approaches
1. **Real path with a remembered list (chosen):** simulated payments enter the inbox exactly like a Safaricom callback; a new table
   remembers each SIM code and its SMS number. The receipt code reads that table to redirect the SMS; Undo uses it to find them.
2. Mark simulated payments inside the payload: the receipt code would have to parse JSON; Undo would scan the inbox. Rejected.
3. A separate fake ledger: would not exercise the real screens. Rejected.

## Decisions
- **Development only.** `SimulatorOptions.Enabled` = Development (or `Simulator:Enabled=true` outside Production, for tests). When off,
  no simulator endpoint is mapped (404) — payment/scenario previews, reminder preview, pull now, real runs, status, undo — and the
  menu item is hidden (GET /api/automation/simulate/available).
- **Real runs** need no database allowlist any more (Enabled is enough), except **Run reminders now**, which still needs the
  database in `Simulator:RealRunDatabases` (it texts every debtor; owner informed).
- **SMS redirect:** every real simulated payment requires "Send SMS to" (a valid Kenyan mobile). Stored in `dbo.simulated_payment`.
  Receipt and thank-you SMS for that SIM code go to that number instead of the customer (text unchanged; SMS-not-allowed still skips).
- **Random scenarios: Save for real** — same five cases as the preview, queued through the real path with the company's real
  settings (no "as if" switches). The screen polls a status call per code: received, matched (account, month), receipt (phone, status).
  A confirmation dialog names the company first.
- **Undo simulated payments** — for each remembered, not yet undone code: matched → Billing reversal "Simulated payment undone"
  (which releases the M-Pesa row) then delete the M-Pesa row; unmatched → delete the M-Pesa row; still being processed → left with a note.
  Failures (e.g. a month edited since) are listed; the rest are marked undone.
- **Migration 027** `dbo.simulated_payment(transactionid PK, smsphone, scenario, username, createdutc, undoneutc, undonenote)`.

## Non-goals
Redirecting monthly reminders; undoing receipts already sent.
