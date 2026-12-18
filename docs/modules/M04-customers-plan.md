# M04 — Customers port plan

Status: **plan only, awaiting owner decisions** (18 December 2026). No code, migration or database change yet.

## Source trace

Primary UniversalServices and UniversalServices-lic are **byte-identical** for every customer file: Frm/Client/Customer, CustomerList, FindCustomer (each with its Designer), Services/Repositories/CustomerService.cs, Services/Interfaces/ICustomerService.cs, Models/customer.cs, Models/system_code.cs. Primary is used as the source.

**CustomerList:**
- **Grid:** id, account, Name, MpesaName, contact1, Contact2, Estate, Estate No, House No, Account Date, Category, Pay.Period, Prev.Payment, status, charges, CurrentBalance, SmsAllowed, WhatsAppAllowed.
- **Loading:** it loads all customers via BaseSql (customer LEFT JOIN estate). BaseSql doesn't select currentbalance, so that column always shows 0.
- **Filter:** client-side "contains" on MpesaName or name (case-insensitive), contact1 or contact2.
- **Buttons:** New, View/double-click, Excel Upload / Import to Db / Export / Template.

**Customer form fields:**
- Account (read-only; the next code is shown on load), Full name, M-Pesa name (a "copy from name" checkbox), Tel 1, Tel 2.
- Status (Active/InActive), Account date, Category (Cash/Credit).
- Estate, with a + button that opens the estate form. House no. and Road (CustomerRd).
- Payment period (Monthly=1, Quarterly=3, Half yearly=6, Yearly=12), Charges (defaults from the estate, for new customers only), Last pay date, Opening balance (txtBalance → currentbalance).
- SMS allowed, WhatsApp allowed, First payment month (default: next month, or the current month when the company setting CurrentMonthAsStartMonth is on).
- Validation order: name; M-Pesa name; Tel 1; payment type; status; category; first payment month. The estate is not required.
- Name and house no. are saved upper-cased. Buttons: Save (close), Save More (clear), Close.

**New customer save** (separate statements, no transaction):
1. Account = `CA{system_code.customer_acc}`; house code = `estate.estate_no + RIGHT(start_no,3)`.
2. Insert dbo.customer.
3. `system_code.customer_acc += 1` (read-then-update).
4. `estate.start_no += 1` (read-then-update).
5. Insert dbo.customer_statement: invoice `OB/{account}`, amount = opening balance, memo `Opening Balance:FP {month}`, comment `Account Opening: {date}`, BillYear = current year, IsOpeningAcc = 1.
6. If Cash **and** Monthly, `MonthlyBilling` inserts a dbo.balance row for the current year: zero months, estate, charges. For 2024 onward:
   - if the account date is after January and the first payment month index > 1, it sets the month column named by (index−1) to `charges × (index−1)`;
   - it then sets OpeningBalance = bf = CBalance = `customer.Balance`. That is an `[Ignore]` property that is always 0, so the opening balance entered is **not** put in the balance row.

**Edit save:** one Dapper.Contrib update of all columns from the form.

## Canonical schema and live data (read-only)

- **dbo.customer:** idcustomer identity PK; account varchar(45) **unique**; name varchar(100); contact1 varchar(10) **unique**; contact2 varchar(10) NOT NULL; status/category varchar(45); account_date date; estate_no varchar(255); gate_house_no varchar(45); paymentperiod int; charges decimal(15,2); previouspaydate date; mpesaname varchar(255) null; estateid int null (no FK); currentbalance decimal(35,2); smsallowed/whatsappallowed bit; FirstPaymentMonth varchar(50) default 'January'; CustomerRd varchar(150) null. No triggers or FKs.
- **Next account:** system_code.customer_acc = 103349, which matches the highest existing CA account + 1.
- **universal tenant:** 2,104 customers (1,764 Active, 340 InActive). Almost all are Cash/Monthly; one is Category "Invoice", one is Half-yearly. 868 have a blank M-Pesa name; 3 have no valid estate.

## Desktop defects found

1. **Edits corrupt the house code.** Loading a customer sets the estate combo, and its change handler replaces the house code with the bare estate code; the next save writes that. **699 live customers** have only the bare estate code, and 51 house codes are duplicated.
2. **Edits reset the first payment month.** It isn't loaded on edit, so it saves the form default.
3. The opening balance can be edited after creation without touching the statement or balance, so they drift apart.
4. Numbering and account increments are not atomic or transactional. A failure part-way leaves a customer without a statement or with numbering that didn't advance.
5. Duplicate Tel 1 (unique index) or over-length values (Tel is 10 characters) fail with raw SQL errors.
6. The list never shows the current balance.

No existing data is repaired by this port (no inferred corrections). Repairing the 699 house codes would be a separate, explicitly approved data task.

## Target (subject to decisions)

- **Replace the prototype** /api/customers endpoints (app.Customers/app.OpeningBalances stay untouched) with canonical dbo.customer access.
- **List:** server-side search (name, M-Pesa name, phone, account, house code), status filter, 15-row paging with a total. 2,104 rows is too many to load in full.
- **Endpoints:**
  - `GET /api/customers?search=&status=&skip=&take=` and `GET /api/customers/{id}` require customers.read.
  - `POST` and `PUT /api/customers/{id}` require customers.write.
  - `GET /api/customers/next-account` shows the expected account only; the server assigns the real one at save.
- **Validation:** desktop order, plus column limits, Tel unique and the allowed values.
- **Saving:** create in one transaction with UPDLOCK on system_code and the estate. Edit uses the same stale-edit 409 check as estates. Audited.
- **UI:** list with pager and a modal form laid out like the desktop.
- **Out of scope:** Excel import/export (a later part).

## Owner decisions (18 December 2026)

- **Create = full desktop parity**, in one transaction:
  - customer, `CA` account from system_code (advanced), house code from the estate (Start No advanced);
  - the OB/account opening statement line;
  - for Cash + Monthly, the current-year balance row using the desktop's exact MonthlyBilling rules (2024+ branch). This includes its quirk that the balance row's OpeningBalance/bf/CBalance is 0.
- **Opening balance is read-only after create.** Corrections belong to M05.
- **Estate change on edit:** the house code is kept when the estate is unchanged. When it changes, the customer gets the new estate's next number and its Start No advances.
- **Excel import/export** is a later part. M04 = list, search, create, edit.

## Parity check against live data

- Only 3 of 196 customers created in 2024 have an OB/ statement line. Cause: desktop InvoicingService.cs:245 deletes statement lines with `paid+amount<=0 AND IsOpeningAcc=0`. Customer creation only set IsOpeningAcc=1 from commit c455c9e (2025-02-06), so earlier zero-amount opening lines were cleaned up. Every 2024 customer with a non-zero opening balance still has its line. The data is consistent with the traced source, and the web writes IsOpeningAcc=1 like the current desktop.
- **Balance month columns** (decimal(15,0)) hold amounts *paid* per month (payment matching adds to them). The MonthlyBilling "prepaid" entry `charges × (FP−1)` in month (FP−1) therefore marks the months before the first payment month as settled. The column type rounds it to whole shillings, as in the desktop.
- **No new customers since 22 Dec 2024** in universal. Balance rows for later years come from the yearly balance creation (spCreateBalances), which is not part of this module.
