# Bulk M-Pesa matching and unique phone numbers — design (26 December 2026)

## Why

When **Match received payments automatically** is off, and for every SMS payment, each M-Pesa payment has to be matched by
hand, one dialog at a time. The desktop MatchPayments screen (Matching tile) matched a whole batch: Find Matching(Name) /
Find Matching(Tel), By Month, Remove, then **Update Matched** posted every row at once. The web needs the same, safely.

Matching by phone only works if a phone number identifies one customer, so the owner rule is restated here:

> A phone number belongs to one customer only. A customer may register two numbers; both must be unique to that customer.

## What exists today

- Customer save (web) already enforces the rule for new and changed numbers: tel and second tel must differ, and neither may
  be anyone else's tel or second tel (`SqlCustomerStore.EnsurePhonesFree`). `dbo.customer` has a unique index on `contact1` only.
- Old data breaks the rule (read-only count, 26 Dec 2026):

  | Database | Customers | Numbers on 2+ customers | Customers affected | Same number twice on one customer | Not 07/01 + 8 digits |
  |---|---|---|---|---|---|
  | KijaniWaste | 1,780 | 22 | 45 | 12 | 28 |
  | universal | 2,105 | 2 | 4 | 3 | 13 |

- Automatic matching (M24) posts only when exactly one customer matches; otherwise it logs the reason and leaves the payment.

## Approaches

1. **Desktop copy**: find by name or tel, take the first customer found, one month for the whole batch. Rejected: it picks
   arbitrarily when a number or name is shared and can post to the wrong customer.
2. **Review then post (chosen)**: the server proposes one customer per payment with the M24 rules, the user reviews and
   ticks, the server posts each ticked payment separately with the manual-match checks.
3. **"Run auto matching now"** button that just runs M24 on old payments. Rejected: no review, and it does not cover SMS
   payments or the "one chosen month" desktop mode.

## Design

### A. Unique phone numbers

1. Keep the save rule as it is: refuse any new or changed number used by another customer, and the same number twice.
2. **Owner (26 Dec 2026): numbers are saved normalized, starting 07, 01 etc., never 254/+254.** On save `+254712345678`,
   `254712345678`, `712345678` and `0712 345 678` become `0712345678`. A saved number is 10 digits starting with 0; anything
   else is refused. Uniqueness compares the normalized form, so an old `254712345678` and a new `0712345678` are the same
   number. An old number left unchanged on edit is kept as it is so the customer stays editable.
2a. Existing numbers in 254/+254 form are converted by an admin action on the list in A.3 (**Convert to 07 form**), which
   converts only numbers whose 07 form is free and reports the rest. No migration rewrites live data.
3. **Phone numbers to fix** list (Customers screen, admin and users with customer edit): every number on more than one
   customer, the same number twice on one customer, and numbers not in 07/01 form, with the customers, so they can be fixed. Opening a customer from it opens the normal edit dialog.
4. Editing a customer whose number is shared shows a warning naming the other customer; other changes can still be saved
   (blocking them would stop urgent edits). Changing the number to another used number is refused, as today.
5. No database unique index on `contact2` while old duplicates exist (it would fail); can be added in a later migration once
   the list is empty.

### B. Match several (M-Pesa › Payments)

1. Button **Match several** (same permissions as one-by-one matching). Works whether automatic matching is on or off.
2. **Find matches** for unmatched payments in the current date range (and search), SMS and API alike. Rules, per M24:
   Paybill — system account number, then ID number, then phone; Buy Goods or SMS — saved M-Pesa name, then phone.
   A phone matches tel or second tel, compared as in A.2.
3. **Review table**: Received, Trx, Payer, Amount, Customer (account · name), Month, Status.
   - Exactly one customer: ticked.
   - Two or more customers (shared number or name) or none: shown with the reason, cannot be ticked; match by hand.
   - No unpaid billed month this year / no billing this year: shown with the reason, cannot be ticked.
4. **Month**: "First unpaid month" (default; desktop Auto Allocate on) or one chosen month of this year for all (desktop
   Auto Allocate off). Current year only, as in manual matching. In "first unpaid month" mode the month is worked out again
   when each payment is posted, so two payments from one customer in the same run go to two consecutive open months.
   The posting date is the M-Pesa transaction date when it is this year and not in the future, otherwise today (M24 rule).
5. **Post ticked**: each payment in its own transaction with the same checks as the match dialog (trx number, amount and
   match revision unchanged; billing lock). A failure skips that payment only. Receipts as today: at most one SMS per payment.
6. Result: "Matched 14 · Skipped 3" with each skipped payment and why. Each match is written to the automation log
   (kind Matching, by the signed-in user).
7. Limit: 200 payments per run.

## Non-goals

- No automatic merging of customers; no migration rewriting numbers (conversion is the admin action in A.2a).
- No change to automatic matching on arrival.
- No matching into earlier years.

## Left to the builder

Endpoint shapes, paging of the review table inside the dialog, exact wording of reasons (reuse M24 wording).
