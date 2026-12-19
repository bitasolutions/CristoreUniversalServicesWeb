# M12 Invoices, payments received and money accounts — design

Date: 19 December 2026. Status: awaiting owner approval.

## Intent

Credit customers are billed for services by invoice, and the business needs to print or send that invoice as a PDF and record
the money that comes in against it. Money comes into, and goes out of, a small set of money accounts (Petty cash, Mobile money
and the business's bank accounts), so the owner can see what each account should hold. Expense payments (M11) use the same
accounts, so one place shows money in and money out.

## Owner decisions (19 December 2026)

- Only **credit customers** can be invoiced.
- **Receivables shows invoices only.** Regular (cash/service) customers are not invoiced and their monthly bills are out of
  scope: the web app does not create regular bills yet, and that billing must be checked in the desktop before it is built.
- Payments received use exactly **three modes: Cash, M-Pesa, Bank transfer.**
- **Money accounts** with an opening balance. **Petty cash** and **Mobile money** are seeded as defaults; the user adds bank
  accounts. Payables (expense payments) use the **same accounts**.
- **PDF:** reuse the salon frontend's jsPDF renderer (`D:\project\SpaSalon\CristoreSalonSpa\frontend`,
  `core/services/pdf-document-renderer.service.ts`). The same renderer is used for reports from now on; this becomes a UI rule.
- **Approach B:** new web tables. The desktop invoice tables (`invoice_summary`, `invoice_items`, `invoicehistory`,
  `invoicepayment`) and `dbo.accounts` are not read or written; web invoices do not appear in the desktop.

## Goals

1. Create an invoice for a credit customer: pick services (price prefilled from the service, editable), quantity, date, notes.
2. View, print and download the invoice as an A4 PDF with the company masthead and footers.
3. Receive a payment from a credit customer and apply it to their unpaid invoices.
4. Manage money accounts and see each one's balance and movements.
5. Expense payments (paid-now and bill payments) record which account the money left from.

## Non-goals

- Regular customer billing, statements or balances (`dbo.customer.currentbalance` is not touched).
- Transfers between accounts, bank reconciliation, deposits other than invoice payments, credit notes, tax/VAT lines,
  sending invoices by SMS or email.
- Showing web invoices in the desktop.

## Anti-goals (a failure even if it works)

- An account balance that cannot be explained row by row.
- A paid amount or balance that loses cents.
- Editing or deleting money that has moved (payments, paid invoices). Mistakes are reversed, never overwritten.
- A complicated accounting screen. The owner asked for simple and very user friendly.

## Approaches considered

- **A. Reuse the desktop invoice tables** plus additive columns. Desktop would see web invoices; but the tables are loose
  (`invoice_summary.paid` is `int`, the invoice date is text, no keys). Not chosen.
- **B. New web tables (chosen by the owner).** Clean keys, decimals and constraints; the desktop does not see web invoices.
- C. Compute account balances from the payment tables with no movement table. Rejected: opening balances and future movement
  kinds would need a growing union; a single movement table keeps every balance explainable.

## Data (migration `013_invoices_receipts_accounts.sql`, additive, tenant database)

All new tables in `dbo`, money as `decimal(15,2)`, no DELETE grant to `app_runtime`.

- `dbo.money_account` — id, name (unique, trimmed), kind (`Cash` | `MobileMoney` | `Bank`), bank name and account number
  (Bank only, optional), opening balance, opening date, active, created by/at. Seeded once per database: **Petty cash**
  (Cash) and **Mobile money** (MobileMoney), opening balance 0. Exactly one active Cash account and one active MobileMoney
  account (the seeded ones); users add only Bank accounts.
- `dbo.money_movement` — id, account id, date, amount (positive in, negative out), source kind (`InvoicePayment`,
  `ExpensePayment`, `ExpensePaidNow`, `Reversal`), source id, description, username, recorded UTC. Insert only.
  Account balance = opening balance + sum of its movements.
- `dbo.document_counter` — kind (`Invoice`, `Receipt`), next number. Numbers are taken under `UPDLOCK` in the same
  transaction, so they have no gaps. Display: `INV-000001`, `RCT-000001`.
- `dbo.sales_invoice` — id, number (unique), customer id (FK `dbo.customer`), invoice date, due date, notes, total,
  status (`Open` | `Cancelled`), created by/at, cancelled by/at/reason. Paid amount and balance are computed from allocations.
- `dbo.sales_invoice_line` — id, invoice id, service id (nullable FK `dbo.service`), description, quantity, unit price,
  line total.
- `dbo.customer_receipt` — id, number (unique), customer id, date, amount, mode (`Cash` | `M-Pesa` | `Bank transfer`),
  account id, reference (M-Pesa code or bank reference), notes, username, recorded UTC, reversed by/at/reason.
- `dbo.customer_receipt_allocation` — receipt id, invoice id, amount.
- M11 additive columns: `dbo.monthly_expense.accountid`, `dbo.expense_payment.accountid` (nullable; older rows have none).

Permissions (CHECK constraints widened, as in 012): `invoices.read`, `invoices.write`, `payments.receive`,
`accounts.read`, `accounts.write`. Built-in User role gets them (M07 decision: everything except `users.manage`).

## Rules

**Invoices**
- Customer must exist, be Active and have category Credit. The one legacy customer per database with category `Invoice` is
  treated as Credit.
- At least one line; quantity > 0; unit price ≥ 0; total > 0. Date not in the future; due date ≥ invoice date (default:
  invoice date + 30 days).
- Saved invoices cannot be edited. An invoice with no payment applied can be **cancelled** with a reason (kept, shown struck
  through, balance 0). An invoice with payments cannot be cancelled until those payments are reversed.
- Status shown: Unpaid, Part paid, Paid, Overdue (unpaid/part paid past due date), Cancelled.

**Payments received**
- Customer must be a credit customer with unpaid invoices. Amount > 0 and ≤ the customer's total invoice balance
  (no overpayment/credit balance in this version).
- Mode → account: **Cash → Petty cash**, **M-Pesa → Mobile money** (fixed), **Bank transfer → a bank account the user picks**.
  Reference required for M-Pesa and Bank transfer.
- Applied to the customer's open invoices **oldest first** by default; the user may instead tick which invoices and how much.
- Saving writes the receipt, its allocations and one `money_movement` (in) in one transaction.
- Payments cannot be edited. A payment can be **reversed** (with reason, `payments.receive`), which removes its allocations'
  effect and writes an opposite movement. Reversed payments stay visible.

**Money accounts**
- Add/edit Bank accounts: name, bank, account number, opening balance and date, active. Petty cash and Mobile money can have
  their opening balance and date edited but cannot be renamed or deactivated.
- An account with movements can be deactivated, not deleted. An inactive account cannot receive new movements.
- Balance and movement list (date, description, in, out, running balance) per account.

**Expense payments (change to M11)**
- Modes become Cash, M-Pesa, Bank transfer (was Cash, M-Pesa, Bank, Cheque) with the same mode → account mapping.
  Paid-now expenses and bill payments write one `money_movement` (out). Old rows keep their stored mode text.
- Overdrawing an account is allowed (the opening balance may be unknown), but the dialog shows the balance after payment in red.

## API (all tenant-scoped, audited, version tokens as in earlier modules)

- `GET/POST /api/invoices`, `GET /api/invoices/{id}`, `POST /api/invoices/{id}/cancel`
- `GET /api/invoices/{id}/print` — invoice, lines, payments and the company masthead (name, address, contact, email,
  footers), so printing needs only `invoices.read`, not `settings.read`.
- `GET /api/receivables` — now unpaid invoices grouped by customer (replaces the current balance-based list).
- `GET /api/credit-customers?search=` — picker for invoices and payments.
- `GET/POST /api/receipts`, `POST /api/receipts/{id}/reverse`, `GET /api/receipts/{id}/print`
- `GET/POST /api/money-accounts`, `PUT /api/money-accounts/{id}`, `GET /api/money-accounts/{id}/movements`

## Screens

Top menu **Customers ▾**: Customers · Invoices · Payments received · Receivables.
Top menu **Accounts ▾**: Expenses · Expense types · Services · **Money accounts**.

- **Invoices:** list (number, date, customer, total, paid, balance, status), search, status filter, 15-row pager, **New
  invoice**. Row click opens the invoice dialog (view; Print/Download PDF; Cancel when allowed).
- **New invoice dialog:** customer picker (credit customers only), date, due date, lines table (service picker fills
  description and price; quantity; price editable; remove line), notes, total. Save → offers Print.
- **Payments received:** list + **Receive payment** dialog: customer, date, amount, mode, account (bank only), reference,
  invoices with balances and the amounts applied (auto oldest-first, editable). Save → offers Print receipt.
- **Receivables:** unpaid invoices by customer with totals and overdue amount; Receive payment from a row.
- **Money accounts:** accounts with balances; New bank account; account dialog with its movements.
- Usual UI rules: modal forms, no outside-click dismissal, scroll inside the screen, pager rule, full-width text areas.

## PDF (frontend)

- Add `jspdf` and `jspdf-autotable` (same versions as salon) and port `PdfDocumentRendererService` into
  `frontend/src/app/shared/pdf/` with the salon-only parts (thermal receipts, barcodes, branches, tills, commissions) left out:
  masthead, title, meta block, items table, totals, footer, `renderTableReport`.
- Invoice PDF: masthead, "INVOICE", number/date/due date, bill-to customer (name, account, contact, estate/house), lines table,
  total / paid / balance due, notes, payment instructions from footers. Receipt PDF: same masthead, "PAYMENT RECEIPT",
  amount, mode, reference, invoices paid.
- Shown in a preview dialog with Download and Print.
- UI rule added to `docs/UI_RULES.md`: all PDFs and reports use this shared jsPDF renderer (replaces the server-side PDF
  wording).

## Tests

Backend integration tests on isolated databases, as in M11: credit-only invoicing, numbering without gaps, cancel rules,
oldest-first allocation, overpayment refused, reversal, mode → account mapping, account balance = opening + movements,
expense payment movements, tenant isolation, permissions. Frontend build. Owner tests the UI.

## Left to the builder

Exact column lengths, index choices, component split, PDF spacing, wording of messages.
