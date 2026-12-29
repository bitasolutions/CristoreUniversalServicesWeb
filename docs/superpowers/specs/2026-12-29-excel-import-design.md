# Excel import of estates and customers (new company onboarding) — design

Owner request (29 December 2026): "Add importing from excel — estates, customers. User downloads template, fills the data in that format,
then upload and save. Add validation to imports." Follow-up: "new company onboarding; template should ask for all data required for
signup; upload estates first; when uploading customers they set estate, system finds id from db; follow same flow for registering a
customer; in template add a column to specify invoice (credit) and Cash." Approach chosen: "server reads the Excel, approved".

## Why

A new company arrives with its estates and hundreds of customers in a spreadsheet or register. Typing them one by one is slow and
error-prone. The import must leave the company exactly as if every customer had been entered through **New customer**.

## Goals

- Estates screen: **Download template**, **Import** (upload → check → save).
- Customers screen: the same, run after the estates exist.
- Every row is checked with the same rules as the forms; the screen lists every problem as "Row N, Column: message".
- **Save** is possible only when the whole file has no errors, and saves the whole file in one transaction (all or nothing).

## Non-goals

- Updating existing estates or customers from a file (create only). An estate code or name that already exists is an error.
- CSV or .xls (old format). Only .xlsx.
- Importing balance history, payments or bills. The opening balance is the only money figure.

## Anti-goals

- Half an import saved. A file is either fully saved or nothing changes.
- A second, looser customer-creation path. The import calls the same create code as the form.

## Decisions

**Library:** ClosedXML (MIT) in the SQL Server infrastructure project reads and writes .xlsx. The server builds the templates.

**Transport:** the browser sends `{ fileName, content }` (content = base64 of the .xlsx) as JSON through the existing API client and CSRF,
max 5 MB file, max 5,000 data rows per sheet. Templates download through the existing `api.download` (blob).

**Endpoints** (tenant-scoped like every other):
- `GET /api/imports/estates/template` (estates.write) → `estates-template.xlsx`
- `POST /api/imports/estates/check` (estates.write) → result, nothing saved
- `POST /api/imports/estates/save` (estates.write) → result; saves only when there are no errors
- `GET /api/imports/customers/template`, `POST /api/imports/customers/check`, `POST /api/imports/customers/save` (customers.write)

Result: `ImportResult(int Rows, IReadOnlyList<ImportError> Errors, int Saved)`, `ImportError(int Row, string Column, string Message)`.
Row = the Excel row number. Save with errors returns 200 with `Saved = 0` and the errors (nothing written).

**How checking works ("same flow"):** check and save run the same code: open one transaction, take each row in a savepoint, run the
existing create logic (estate create / customer create, refactored to accept an open connection and transaction), and on a validation
error roll back to the savepoint and record the message. Because earlier rows are inserted inside the transaction, duplicates inside the
file (same tel, same ID number, same estate code) are caught exactly as duplicates in the database are. Check always rolls back; save
commits only when no row failed. Account numbers, house codes and system account numbers are therefore only consumed by a real save.
Errors not raised as validation (`ArgumentException` / `ConcurrencyConflictException`) abort the import with the usual problem response.

**Estates template** (sheet "Estates"): Code*, Name*, Start no* (default 1 when blank), Charges*. Same rules as New estate.

**Customers template** (sheet "Customers", plus an "Instructions" sheet and a hidden "Lists" sheet feeding drop-downs):

| Column | Required | Rule / default |
|---|---|---|
| Name | yes | as form |
| M-Pesa name | yes | as form |
| Tel | yes | 07/01 + 8 digits; 254/+254 accepted and rewritten; text-formatted column |
| Second tel | no | as form |
| ID number | when the company requires it | text-formatted column |
| Type | yes | Cash or Credit; "Invoice" accepted as Credit (drop-down) |
| Estate | yes | estate code or name, matched case-insensitively to an existing estate (drop-down of current estates) |
| House no. | no | as form |
| Road | no | as form |
| Payment period | yes | Monthly, Quarterly, Half yearly, Yearly (drop-down); blank = Monthly |
| Charges | no | blank = the estate's charges |
| Account date | no | blank = today; must be in this year up to today (form rule) |
| First payment month | no | blank = the form default for the account date (drop-down) |
| First payment year | no | blank = the M33 default; this year or next |
| Opening balance | no | blank = 0; what the customer owes at onboarding |
| Last pay date | no | blank = account date |
| SMS allowed | no | Yes/No, blank = Yes |
| WhatsApp allowed | no | Yes/No, blank = No |
| Pickup day | no | Monday–Saturday or blank (drop-down) |

Status is always Active. Header row is row 1; the reader matches columns by header text (case-insensitive), so column order does not
matter; a missing required column is one error on row 1. Fully empty rows are skipped. Excel dates and numbers stored as numbers or text are
both accepted.

**Screens:** Estates and Customers each get **Import from Excel** (write permission only) opening a modal: step 1 "Download template",
step 2 file picker (.xlsx), **Check file** → row count and an error table (scrolling inside the dialog); **Save N rows** enabled only with
zero errors; after save, a message and the list reloads. No outside-click dismissal; busy indicator while checking/saving.

## Constraints

- One application URL, database per tenant; the import only touches the signed-in company's database.
- No migration needed.
- Admin full access; other users need estates.write / customers.write.

## Left to the builder

Exact ClosedXML calls, the drop-down list sheet layout, error message wording beyond reusing the form messages.
