# M28 Match several and phone numbers — handoff (26 December 2026)

Design: `docs/superpowers/specs/2026-12-26-bulk-mpesa-matching-design.md`. Plan: `docs/superpowers/plans/2026-12-26-bulk-mpesa-matching.md`.

## What it does

### Phone numbers (owner rule)

- A number belongs to one customer. A customer may have two numbers; both must be unique to that customer and differ from each other.
- **Numbers are saved as 10 digits starting with 0 (07…, 01…), never 254/+254.** On save, `+254712345678`, `254712345678`,
  `712345678` and `0712 345 678` become `0712345678`. Anything else is refused: "Tel number must be 10 digits starting with 0, for example 0712345678."
- Uniqueness compares the 07 form, so an old `712345678` and a new `0712345678` are the same number.
- An old number left unchanged on edit is kept as it is, so those customers stay editable.
- Customer dialog: a number typed as +254/254/9 digits is rewritten to 07 form on leaving the field. Opening a customer whose number
  is also on another customer shows an amber warning; saving is still allowed.
- **Customers › Phone numbers to fix** (users with customer edit): numbers on more than one customer, the same number entered twice,
  and numbers not in 07 form. Each customer opens the normal edit dialog.
- **Convert to 07 form** (admin only, on that list): converts readable numbers (e.g. `712345678`) where the 07 form is free; one
  transaction per customer, audited (`CustomerPhoneConverted`). Numbers whose 07 form belongs to another customer are listed as skipped.

Live data, read-only count on 26 Dec 2026: no 254-form numbers exist (universal columns are 10 characters). KijaniWaste has 22 numbers
on 2+ customers (45 customers), 12 entered twice, 28 not in 07 form (mostly 9 digits without the 0, some typos such as 872…, O74…);
universal 2 / 4 / 3 / 13.

### Match several (M-Pesa › Payments)

- Button **Match several** (same permissions as matching one payment). Works whether automatic matching is on or off, SMS and API payments.
- **Post to**: First unpaid month (default) or one month for all. Current year only.
- **Find matches**: unmatched payments in the screen's dates and search (at most 200). Rules as automatic matching: Paybill API
  payments by system account number, then ID number, then phone; Buy Goods and SMS payments by saved M-Pesa name, then phone. Phones
  compare in 07 form.
- Ticked: exactly one customer and a month. Greyed with the reason: "2 candidates", "No match", "No 2026 billing", "No unpaid billed month in 2026".
- **Post ticked**: each payment in its own transaction with the manual-match checks; the customer match is re-checked. In first-unpaid
  mode the month is worked out when posting, so two payments from one customer go to two consecutive months. Posting date: the M-Pesa
  date when it is this year and not in the future, otherwise today. One receipt SMS per payment (as today). Each match is audited
  (`MpesaPaymentMatched`, `bulk: true`) and logged (Automation log › Matching, "… (Match several)").
- Result: "Matched X · Skipped Y" with each skipped payment and why ("Already matched", "The customer match changed; match it by hand",
  "Changed since the list was made; find matches again", …).

## Deploy notes

- **No migration.** No live data is rewritten except by the admin Convert action.
- Automatic matching (M24) now also finds customers whose stored number lacks the leading 0.

## Follow-up (26 Dec 2026)

- **Phone saves wait in line.** The duplicate-number check on save no longer locks other customers' rows (two saves on two
  customers could deadlock). Each phone save takes one transaction lock (`cristore-customer-phones`, sp_getapplock) first.
  Test: `CustomerTests.PhoneChangeIsNotBlockedByAnotherCustomerBeingSaved` (failed before the change, passes after).
  Gap: a desktop save does not take this lock; the contact1 unique index still guards the first tel.
- **Pull numbers in 07 form.** Already done by `PaymentIntakeRules.RealPhone` for pull and callback; masked numbers stay empty.
- **Pull never re-applies.** Already guarded by the unique `mpesa_details.transaction_number` (present in KijaniWaste and
  universal; the pulled copy becomes `duplicate` and is not matched), the deleted list, and `MpesaReferenceGuard` (a code
  already on a hand-entered payment is skipped: "This transaction number is already recorded."). Now pinned by
  `PullAutoMatchTests` (3); the hand-entry test was checked to fail with the guard switched off.
- Full backend suite 393/393 passed.

## Owner test checklist

1. New customer with tel `+254 7xx xxx xxx` → saved as `07…`. Tel `12345` → refused with the 07 message.
2. Edit an old customer whose tel is 9 digits, change only the name → saves, tel unchanged.
3. Tel already on another customer (in any form) → refused, naming the customer.
4. Customers › Phone numbers to fix → shared, entered twice and not-in-07-form lists match the data; open a customer from it.
5. As admin, Convert to 07 form → converted count; numbers whose 07 form is taken are listed as skipped.
6. M-Pesa › Payments › Match several → Find matches; check ticked and greyed rows; untick one; Post ticked → result; list refreshes on Close.
7. Two payments from one customer, First unpaid month → two consecutive months.
8. Choose a month (e.g. March) → all posted to March.
9. A user without billing payments permission does not see Match several.

## Tests

- `RulesTests` (phone normalizer), `CustomerTests` (+5: 07 form on create/edit, legacy kept, 9-digit owner found, bad format),
  `PhoneIssueTests` 4, `BulkMatchTests` 8 (fixed 2033 clock). Full backend suite 389/389 passed on 26 Dec 2026. Headless browser checks with a stubbed API at 1280×720 and 910×512.
