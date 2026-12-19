# M12 Invoices, payments received and money accounts

Owner decisions (19 Dec 2026):
- **Only credit customers are invoiced.** A credit customer is an Active customer whose category is Credit (or the legacy name Invoice).
- **Receivables list invoices only.** Regular customer billing is out of scope. Before it is ever built, it must be checked against the desktop. No bills are created.
- **Three payment modes, and only three:** Cash, M-Pesa and Bank transfer.
  - Cash goes to **Petty cash**.
  - M-Pesa goes to **Mobile money**.
  - Bank transfer goes to a bank account the user picks.
  - Petty cash and Mobile money are seeded with an opening balance that can be edited. Users add bank accounts themselves.
  - Expense payments (payables) use the same accounts.
- **Approach B:** new web tables. The desktop invoice tables and the unused `dbo.accounts` are not touched.
- **PDFs:** generated with the salon's jsPDF renderer, now shared in `frontend/src/app/shared/pdf`. It is a rule in docs/UI_RULES.md for every PDF and report.

Spec: docs/superpowers/specs/2026-12-19-m12-invoices-receipts-accounts-design.md. Plan: docs/superpowers/plans/2026-12-19-m12-invoices-receipts-accounts.md.

## Migration 013_invoices_receipts_accounts.sql (additive)
- **New permissions:** invoices.read, invoices.write, payments.receive, accounts.read and accounts.write. The built-in User role gets all five.
- **Money tables:**
  - `money_account`: Petty cash and Mobile money are seeded once. There is exactly one Cash account and one MobileMoney account.
  - `money_movement`: every amount that goes in or out of an account.
- **Invoice and receipt tables:**
  - `document_counter`: numbers invoices INV-000001 and receipts RCT-000001.
  - `sales_invoice` and `sales_invoice_line`.
  - `customer_receipt` and `customer_receipt_allocation`.
- **Expense tables:** `monthly_expense` and `expense_payment` gain a nullable `accountid`.
- **Desktop guards:** each part that needs desktop tables is skipped when those tables are absent (bare test databases).
- **Grants:** no DELETE anywhere. Movements, lines and allocations are insert-only.

## API
- **Money accounts:**
  - `GET /api/money-accounts`: allowed with accounts.read, expenses.write, expenses.pay or payments.receive.
  - `GET /api/money-accounts/{id}` and `/{id}/movements`: accounts.read.
  - `POST` and `PUT /api/money-accounts`: accounts.write.
- **Invoices:**
  - `GET /api/credit-customers`, `GET /api/invoices`, `/{id}` and `/{id}/print`: invoices.read.
  - `POST /api/invoices` and `/{id}/cancel`: invoices.write.
- **Receipts:**
  - `GET /api/receipts`, `/{id}` and `/{id}/print`: invoices.read.
  - `POST /api/receipts` and `/{id}/reverse`: payments.receive.
- **Receivables:** `GET /api/receivables` now requires invoices.read and lists invoice balances only. The M11 version listed `customer.currentbalance`.
- **Payments that change money:** each one writes a movement in the same transaction.
  - A payment received adds money.
  - A reversal takes the money back out, dated the day it is reversed.
  - An expense paid now, or an expense payment, takes money out.

## Rules
- **Invoices:**
  - Never edited.
  - The due date defaults to the invoice date plus 30 days and cannot be earlier than the invoice date.
  - Cancelling requires a reason, and is refused once any payment has been applied.
- **Payments received:**
  - Never edited; a wrong one is reversed, with a reason.
  - Applied to the customer's unpaid invoices, oldest first by default. The amounts can be edited, but the whole amount must be applied and no invoice can be paid more than its balance.
  - The customer's invoices are locked while a payment is saved, so two clerks cannot overpay the same invoice.
- **References:** required for M-Pesa (the M-Pesa code) and Bank transfer (the bank reference), both for money in and money out. Optional for Cash.
- **Balances:** an account balance is the opening balance plus its movements. It may go below zero; the screen shows that in red.

## Verification
- **Backend:** 115 of 115 internal tests pass. New tests:
  - MoneyAccountTests: 3.
  - InvoiceTests: 5.
  - ReceiptTests: 8, including a deterministic test that two payments cannot overpay an invoice at the same time.
  - ExpenseTests: payments move money out of their account.
  - RulesTests: 4.
- **Frontend:** `ng build --configuration development` has no errors or warnings.
- **Development API:** restarted, and 013 was applied to tenant-a and tenant-b. Both tenants show Petty cash (Cash, 0.00) and Mobile money (MobileMoney, 0.00); checked read-only.
- **Known:** npm audit reports advisories for jspdf 2.5.2. This is the version the salon uses. Upgrading it is a separate owner decision.

## Screens
- **Customers menu:**
  - Customers.
  - **Invoices**: list, New invoice, View / Print / Cancel.
  - **Payments received**: list, Receive payment, receipt view with Print and Reverse.
  - **Receivables**: invoice balances, with a Receive button on each row.
- **Accounts menu:** **Money accounts**. The list shows balances. Clicking a row opens the account's details and its money in and out (15 rows, More). New bank account is also here.
- **Expense dialogs:** New expense (Paid now) and Pay expense use the shared mode fields: mode, account, reference, and the account balance after the payment.

## Owner UI checklist
1. **Money accounts:** check that Petty cash and Mobile money are listed. Set an opening balance on each. Add a bank account, then try a duplicate name; it must be refused.
2. **New invoice:** search for a credit customer, add two lines (one from the service list, one typed) and save. The number is INV-…, and the due date is 30 days after the invoice date.
3. **Credit customers only:** a Cash or Regular customer must not appear in the customer search.
4. **Invoice PDF:** View the invoice, then Print / Download. Check the company header, Bill to, the lines and the totals. Download and print from the preview.
5. **Receive payment:**
   - Use Receivables → Receive, for a customer with two invoices.
   - Enter less than the total owed. It is applied oldest first.
   - Change the split, and check that Save is blocked until Unapplied is 0.
   - Save. The receipt opens, and you can print it.
6. **Each mode:**
   - Receive by Cash: Petty cash goes up.
   - Receive by M-Pesa with a code: Mobile money goes up.
   - Receive by Bank transfer with a reference, choosing the bank account: that account goes up.
7. **Reverse a payment:** open the receipt and Reverse it with a reason. The invoice is unpaid again and the account balance goes down.
8. **Cancel an invoice:** cancel one with nothing paid, giving a reason. Then try to cancel one that has a payment; the Cancel button must not be shown.
9. **Expenses:** pay one expense by each mode (New expense → Paid now, and Pay on a bill). Check that each account's balance goes down and that its movements list the payment.
10. **Receivables:** shows invoice balances only. A customer with a regular balance but no invoices is not listed.
11. **Permissions:** a user without invoices.read has no Invoices, Payments received or Receivables items. A user without accounts.read has no Money accounts item.
