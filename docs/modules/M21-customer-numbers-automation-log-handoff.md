# M21 Customer numbers, account-number SMS and automation log — handoff (24 December 2026)

Part 1 of the M-Pesa automation design (`docs/superpowers/specs/2026-12-24-mpesa-automation-design.md`, sections A, F, G).
Plan: `docs/superpowers/plans/2026-12-24-mpesa-automation-part1.md`. New in the web port; the desktop had none of this.

## What changed

- **Customers** have two new fields:
  - **ID number**: optional; trimmed, upper-cased, inner spaces removed; unique within the company; blank is stored as empty (NULL).
  - **System account number**: the company letter plus a running number (K1, K2, K3…). It is read-only and never reused.
  - Both fields can be searched in the customer list. The list has a sortable **System acc.** column, where K2 sorts before K10.
- **Settings › Company settings › Customer numbers** (card and dialog):
  - **Company letter**: 1 to 5 letters A–Z. It locks once any number has been issued.
  - **Require an ID number for every customer**: when on, a new customer cannot be saved without an ID number. An existing customer without one can only be saved after an ID number is entered. (Owner confirmed this on 24 December 2026.)
  - **Assign system account numbers**: numbers every customer who has none, oldest customer first (by customer id). Run it again later and it numbers only customers added since.
  - A new customer gets the next number automatically once a letter is set.
- **Send account number**: in the customer dialog, **Send by SMS** next to the system account number.
  - It needs `messages.send` and a customer who has a number.
  - It uses the SMS template titled **ACCOUNT NUMBER**.
  - The new template tags are `<SysAcc>` (the customer's number) and `<Paybill>` (Settings › M-Pesa API Till no, or Head-office code if Till no is empty).
- **Bulk sending**: use Messages › SMS debt reminders. Choose the clients and the **ACCOUNT NUMBER** template; each client gets their own number. A client without a number is shown as not eligible ("unresolved placeholder").
- **Settings › Automation log** (menu, and a Home card under Administration):
  - Every automatic action, newest first: time (EAT), kind, status (done / skipped / failed), account, customer, phone, reference and message.
  - Filters: from/to date, kind and search. **Excel** exports the whole filtered log, up to 5,000 rows.
  - Part 1 records number assignment and every account-number SMS outcome, including refusals.
- **Permissions**: no new permission was added.
  - The log and the Customer numbers settings use `settings.read` / `settings.write`.
  - Sending uses `messages.send`, limited to 5 a minute per user, the same as Test SMS.

## How to try it

1. Settings › Customer numbers › Edit → company letter `K` → Save.
2. **Assign system account numbers** → confirm. The note says, for example, "Assigned K1–K1780 (1780 customers)." The letter is now locked.
3. Messages › Message templates → new SMS template titled `ACCOUNT NUMBER`, for example: `Dear <Customer Name>, pay to Paybill <Paybill> account <SysAcc>.`
4. Customers → open a customer → **Send by SMS** sends a real, chargeable SMS.
5. Settings › Automation log shows both actions.

## Refusals (nothing is sent; the log row is "skipped")

- The customer has no system account number: "Assign system account numbers first."
- SMS is not allowed for the customer.
- The customer's tel number is not a valid Kenyan mobile.
- No template titled ACCOUNT NUMBER exists.
- The SMS settings are incomplete.
- The company uses the mobile-app gateway.
- The rendered message still has a placeholder, for example no paybill is set.

If the SMS API rejects the message or its answer is unclear, the log row is "failed".

## Migration

Tenant migration **`database/universal/022_customer_numbers_automation_log.sql`**. It is additive and safe to run again:

- `customer.IdNo` and `customer.SystemAccountNo`, each with a unique filtered index.
- `company_details.AccountPrefix` and `company_details.RequireIdNo`.
- A `document_counter` row `SysAccount`.
- A new table `dbo.automation_log`; `app_runtime` gets SELECT and INSERT on it.

It is pending on deployed databases and applies on the next Development API restart. KijaniWaste was checked read-only: no SQL module that touches `customer` was compiled with QUOTED_IDENTIFIER/ANSI_NULLS off, so the filtered indexes do not block existing writes.

## Checks run

- Full backend suite **233/233 passed**: 212 earlier tests plus 21 new. No test databases were left over.
- New tests:
  - SystemAccountTests 4
  - AutomationLogTests 2
  - AutomationSettingsTests 7, including three assignments at the same moment, customers created during assignment, and a letter change racing a new customer
  - CustomerTests +2
  - AccountNumberSmsTests 6
- Strict TypeScript passed, and the Angular development build completed.
- Headless Edge check with a stubbed API only, with no console errors. It covered:
  - The settings dialog, before and after the letter locks.
  - Assigning numbers.
  - The customer dialog fields and Send by SMS.
  - The log screen, with UTC shown as EAT and no page scroll.
- No owner acceptance is claimed.

## Next (later parts, each with its own plan)

M-Pesa intake (callbacks per company, pull, Equity/Family), automatic matching and receipts, monthly balance reminders, then the P&L report.
