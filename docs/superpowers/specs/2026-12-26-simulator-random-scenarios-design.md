# Automation simulator: random scenarios — design (26 December 2026)

## Intent
The owner: typing a whole made-up payment is too much work. One press should pick 5 random customers and rehearse
payments that cover the usual cases (exact, more, less, matched another way, no match); only Paybill or Buy Goods is chosen.

## Approaches
1. **Server builds the 5 payments and runs the existing preview on each (chosen).** Same rehearse-and-undo path as
   the Payment tab, so nothing is saved or sent and results are exactly what the real jobs would do.
2. Browser picks customers and calls the preview 5 times: needs customer balances and system numbers in the browser and 5 round trips.
3. A dedicated batch preview in one transaction: payments would see each other's postings; harder to keep separate.

## What it does
- New first tab **Random scenarios** (default) on Settings › Automation simulator (Admin only). Inputs: Paybill / Buy Goods,
  "As if auto matching were on", "As if payment receipts were on"; button **Run 5 random**. Each press picks new customers.
- Picks random **Active customers with billing this year**, preferring those who owe. Five payments, in this order:
  1. **Exact** — what they owe now (1,000 when they owe nothing).
  2. **More** — what they owe + 500.
  3. **Less** — half of what they owe (rounded down to whole shillings, at least 1).
  4. **Another way** — Paybill: no account typed, phone only; Buy Goods: phone only, unknown payer name. Amount = what they owe.
  5. **No match** — an unknown account number, a phone that no customer has, name "SIM UNKNOWN PAYER", 1,000.
  Cases 1–3: Paybill types the system account number (ID number if none; phone only if neither — the case says so);
  Buy Goods sends the saved M-Pesa name (or the name) and the phone.
- Each payment runs through the existing payment preview (own transaction, always rolled back).
- Results table: case, customer, amount, matched (yes / why not), month, owed before → after, SMS (would be sent / why not).
  Selecting a row shows the full step detail as on the Payment tab.
- Fewer customers than cases: the missing cases are left out with a note; none at all: 400 "No active customers with {year} billing to pick from."

## Non-goals
No saving, no real SMS, no guaranteed duplicate-phone case (only if picked), no change to the Real test run tab.

## Left to the builder
Layout within the UI rules (no page scroll), the random phone generator (must not belong to any customer).
