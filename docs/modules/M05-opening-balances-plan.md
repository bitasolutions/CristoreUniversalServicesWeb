# M05 — Opening balances port plan

Status: **decided and implemented** (19 December 2026). See the owner decisions below and M05-opening-balances-handoff.md. The owner chose to continue before manual testing of M02.1–M04.

## Source trace

Primary UniversalServices and UniversalServices-lic are **byte-identical** for Frm/Invoices/CustomerOpeningBalance(.Designer).cs. Primary is used as the source.

The dialog is opened only from **Frm/Invoices/GeneralList**, the desktop's yearly balances grid (one dbo.balance row per customer per year). Its two buttons:
- **radButton6, "opening balance" mode (isCharges=false).** Fields: Customer (read-only), Charges, Month, Annual Balance (helper: charges × selected month number, or × 12), Balance Forward. Validation: annual entered; balance forward entered; charges > 0. One transaction:
  - `UPDATE dbo.balance SET cbalance=@annual, bf=@bf, charges=@charges, openingbalance=@annual+@bf WHERE account=@account` (**no year filter**: every year's row for the account).
  - If an `OB/{account}` statement line exists, `SET paid=@bf` on it. Otherwise insert one with amount=@bf, memo `OPENINGBAL`, comment `CUSTOMER OPENING BALANCE`, billyear = the current year, and IsOpeningAcc left at 0.
- **radButton5, "charges" mode (isCharges=true).** Validation: charges > 0. One transaction:
  - `UPDATE dbo.customer SET charges` for the account.
  - paid = (sum of the 12 month columns − bf) of the selected year's row.
  - `UPDATE dbo.balance SET charges=@charges, cbalance=charges×12−paid WHERE account=@account` (**no year filter**).

The rest of GeneralList is out of scope for M05: payment entry by cell edit, yearly balance creation, monthly billing rollover, printing, export, and the peter-only "remove all data".

## Live data (universal, read-only)

- **dbo.balance rows per year:** 2022: 1,658; 2023: 1,837; 2024: 1,857; 2025: 1,762; 2026: 1,762. 2,001 accounts have more than one year. For 1,823 of them bf differs between years (set by the yearly rollover), so the year-less update has not been flattening history at scale. 91 accounts have the same non-zero bf in every year, which could be coincidence or the dialog.
- **OB/ statement lines:** 1,453, one per account at most. **None** has paid ≠ 0 and **none** has memo `OPENINGBAL`. The dialog's statement handling (paid=bf on an existing line, or a new `OPENINGBAL` line) has therefore never left a trace. Every OB line comes from customer creation or import (amount = opening balance, paid 0).

## Desktop defects / risks

1. **No year filter:** both modes change every year's balance row for the account, including closed past years.
2. **Statement semantics:** an existing OB line gets `paid = bf`, which turns a debt into a payment, while the insert path records bf as `amount`. The two paths contradict each other, and the live data never exercised them.
3. **No audit and no reason** for a financial correction.
4. **Charges mode** recalculates cbalance for all years from one year's payments.

## Proposed web module (subject to decisions)

- **Opening balances screen:**
  - Choose a year (years present in dbo.balance) and search customers (name, account, house code), filtering by estate.
  - Server-side paged list of that year's balance rows: account, name, estate, charges, balance forward, opening balance, current balance (cbalance), total paid in months.
  - Row actions "Opening balance" and "Charges" open modal forms like the desktop's, including the annual-balance helper (charges × month).
- **Server-side:** validation, one transaction, row-level stale-edit 409, an audit with before/after values and a **reason**, permissions `opening-balances.read` and a new `opening-balances.write` (Admin needs no grant).
- **Tenant migration 006:** runtime grants (customer_statement UPDATE only if a decision needs it). No schema change.

## Owner decisions (all recommended options)

1. **Year scope:** a correction changes only the selected year's balance row.
2. **OB statement line:** set its **amount** to the new balance forward (not `paid`); if missing, insert one with IsOpeningAcc=1.
3. **Reason:** required for every correction and stored in the audit.
4. **Charges mode:** included, scoped to the selected year.

## Implementation interpretation (made during the port)

These follow from the decisions and from the live data below. Each one is recorded in the audit details.

- **The OB line follows its own bill year.** Each account has at most one `OB/{account}` line, and it belongs to one bill year. 1,411 of the 1,453 lines are bill year 2022, and 1,412 equal that year's bf; only 2 equal the 2026 bf. So:
  - the line's amount is set only when the selected year **is** the line's bill year;
  - correcting another year leaves the line unchanged;
  - a missing line is inserted only when the selected year is the account's **first** balance year, with the desktop memo `OPENINGBAL` and comment `CUSTOMER OPENING BALANCE`, bill year = the selected year, and IsOpeningAcc=1.

  This stops a later-year correction from rewriting or duplicating the original opening debt.
- **The customer's charge follows the latest year only.** Charges mode updates `customer.charges` (the current billing rate) only when the selected year is the account's latest balance year. Correcting an older year changes only that year's row.
- **Balance rows without a customer** (56 in universal) are listed but cannot be corrected.
- **Not changed (desktop parity):** `customer.currentbalance` is not touched by either mode.
