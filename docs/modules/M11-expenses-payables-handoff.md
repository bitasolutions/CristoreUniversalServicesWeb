# M11 Accounts: expenses, payables, receivables, suppliers, expense types, services

Owner decisions (19 Dec 2026):
- **Expense types:** seeded without duplicates. An existing database gets only names with no close match: COMMISSIONS, PAPERS, SUBSCRIPTIONS, SAFARICOM CHARGES, REPAIRS. A new database (no types) gets all 12. Duplicate names are refused, ignoring case.
- **Payables:** each expense is either **Paid now** (with how it was paid) or **Pay later** (a bill). A bill is paid with **Pay**, in full or in parts, never more than its balance.
- **Payees:** chosen from a **supplier list**.
- **Receivables:** a simple read-only list of customers whose `customer.currentbalance` is above zero.

## Sources
- **Desktop:** `Frm/Expenses` (ExpenseType, AddExpense, ExpensesList), `Models/expenses_category.cs`, `Models/MonthlyExpense.cs` and `Services/Repositories/ExpensesService.cs`. These files are identical in UniversalServices and UniversalServices-lic.
- **Desktop tables:** `dbo.expenses_category`, `dbo.monthly_expense` and `dbo.service`.

## Migration 012_expenses_payables.sql (additive)
- **New permissions:** expenses.read, expenses.write, expenses.pay, services.read and services.write. The built-in User role gets all five.
- **dbo.monthly_expense gains nullable columns:** supplierid, onaccount, duedate, paymentmode and reference. Rows saved by the desktop have onaccount NULL and count as paid.
- **New tables:** dbo.supplier (with unique names) and dbo.expense_payment.
- **Grants:** SELECT, INSERT and UPDATE. Payments are SELECT and INSERT only. There are no deletes anywhere.

## Verification
- **Backend:** 94 of 94 internal tests pass, including 5 new ones in ExpenseTests.
- **Frontend:** the build has no errors.
- **Development API:** restarted, and 012 was applied to tenant-a and tenant-b. Each tenant now has 16 types, and existing expenses are unchanged.

## Owner UI checklist (top menu Accounts)
1. **Expense types:** add one, then try a duplicate (in any letter case). The duplicate must be refused.
2. **Suppliers:** add one with a phone number. Make one inactive and check that it no longer appears on new expenses.
3. **Services:** add one with charges, try a duplicate name, then edit the charges.
4. **Paid-now expense:** New expense → Paid now → M-Pesa with a reference. Its status shows Paid.
5. **Bill:** New expense → Pay later → supplier and due date. It appears in Payables and under the supplier's Owed amount.
6. **Paying a bill:** pay part of it, and check that the status becomes Part paid. Then pay the rest; the bill leaves Payables.
7. **Overpaying:** try to pay more than the balance. It must be refused.
8. **Filters:** check the expense filters (dates, type, supplier, status and search) and the totals.
9. **Receivables:** filter by estate and search, and check the total.
10. **Permissions:** a user without expense permissions sees no Accounts menu.

## Owner changes, 19 December 2026

- Top menu dropdowns (one page per item): **Customers** → Customers, Receivables (`/customers/receivables`); **Accounts** → Expenses, Expense types, Services (`/accounts/...`); **Suppliers** → Suppliers, Payables (`/suppliers`, `/suppliers/payables`). Single-screen headings stay plain links. Home has a new Suppliers card.
- Suppliers, Expense types, Services and Payables lists now use the records pager (15 rows, More), reset by a new search or filter.
- Paid expenses are final: paid-now expenses, fully paid bills and desktop entries open view-only, and `PUT /api/expenses/{id}` refuses them (400). Unpaid and part-paid bills can still be corrected.

Owner checks: open each dropdown with the mouse and by click; the active heading is highlighted; Esc and clicking elsewhere close it. Open a paid expense: read-only with the "paid" note and no Save.
