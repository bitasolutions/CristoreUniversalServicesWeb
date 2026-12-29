# First payment year guard, new-customer exemption and pickup day

Date: 29 December 2026 (EAT). Owner request: "add a guard when user adds a customer and its in dec and first payment is jan they need to
select the year by default next year. New added customer is exempted when generating for others" and "add garbage pick day, Mon-Sat
customer will be assigned that date, ability to filter customers of certain day, add pickday column". Approved with the pickup day optional.

## Why

A customer registered in December with first payment "January" was billed the whole current year (the month carried no year), and
a customer registered recently could be flagged "No payment 12 months" and set InActive by the new exclude box. Pickup crews need each
customer's collection day.

## Design (approved 29 December 2026)

### First payment year (new customers only)
- The customer form shows **Year** next to First payment month: this year or next year. Default: next year when the month is before the
  account date's month, otherwise this year. A note shows "Billing starts <Month YYYY>".
- `CustomerInput.FirstPaymentYear` (optional). Missing → the same default on the server, so older clients get the guard too. Allowed:
  the account date's year or the next one.
- First payment next year (Cash, monthly): no current-year row; a next-year `dbo.balance` row with `StartingMonth` = the first payment
  month, zero B/F and nothing marked paid. Generate fills its bills when that year is generated.
- First payment this year: unchanged (desktop behaviour, months before it marked as prepaid).
- Known limit: such a customer has no current-year row, so a payment cannot be recorded until next year is generated.

### New customers exempt from exclusion
- "No payment 12 months" is flagged only for customers whose account date is at least 12 months before the business date.

### Pickup day
- Migration `031_customer_pickup_day.sql`: `dbo.customer.PickupDay varchar(9) NULL`, check Monday–Saturday. The desktop ignores it.
- Optional on the customer form ("Not set"); saved on create and edit (an older client that sends no value keeps the stored day).
- Customers list: Pickup day column (sortable) and filter: All days, Monday … Saturday, Not set.

## Approaches
Store the first payment year on the customer (new column) vs decide it at registration only. Chosen: decide at registration — the
balance row it creates is the record; the desktop field FirstPaymentMonth stays a month name.
