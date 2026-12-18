# M03 — Estates port plan

Status: **plan only, awaiting owner decisions** (18 December 2026). No code, migration or database change yet.

## Source trace

Primary `D:\project\ServicesProjects\sqlserver\UniversalServices` and `UniversalServices-lic` are **byte-identical** for every estate file: Frm/Estate/frmEstate(.Designer).cs, Frm/Estate/EstatesList(.Designer).cs, Models/estate.cs, Services/Interfaces/IEstateService.cs, Services/Repositories/EstateService.cs, Helpers/DatabaseHelper.cs, and the CustomerService numbering code. Primary is used as the source. Frm/Estate/CompanyDetail is company settings, not estates; it is out of scope.

Entry points: MainApplication tiles `tileEstates` (list) and `guna2TileButton1` (new estate); Customer form also opens frmEstate.

**EstatesList:** grid columns Id, Estate No, Estate, Numbering (start_no), Charges. Loads all rows; the filter box matches `estate_no.Contains(text)` client-side (code only, case-sensitive). New opens an empty frmEstate; View or double-click opens it for edit; the list reloads after the dialog closes. No delete in the UI.

**frmEstate fields:** Id (read-only), Estate Code, Estate Name, Charges, Start No (digits only, default 1). Save = save and close; Add More = save and clear for another; Close/Escape = cancel. Validation order: name required; code required; code not already used; charges required and > 0. Name and code are saved upper-cased. A blank Start No saves as 1. Errors appear in a message box.

**Persistence:** Dapper.Contrib `SaveUpdateAsync` inserts when Id = 0, otherwise updates every column. `DeleteEstate`/`RemoveAsync` actually performs an update, not a delete, and nothing calls it.

**Use elsewhere:**
- New customer: charges is copied from the estate as the default for new customers only. Existing customers keep their own `customer.charges`; billing reads the customer's value. Changing an estate's charges does not change existing customers.
- Customer house code: `customer.estate_no = estate.estate_no + RIGHT(start_no,3)`. After a customer is saved, `FlagEstateCode` increments `start_no` with a separate read-then-update. So start_no is the estate's next customer number.

## Canonical schema (read-only inspection)

`dbo.estate` in universal and in the Test tenant: `id int identity PK`, `estate_no varchar(5) NOT NULL` **unique**, `estate varchar(255) NOT NULL` **unique**, `start_no int NOT NULL default 1`, `charges decimal(15,2) NOT NULL`. Collation SQL_Latin1_General_CP1_CI_AS (case-insensitive). No triggers, checks or FKs. `customer.EstateId` references it logically (no FK). The universal tenant has 26 estates (start_no 18–488, all charges 300.00) and 2,101 customers with an estate. Stored procedures spCustomersLoadAll/Filter, spCreateBalances, spCustomerCreateByPaymentPeriod and spCreateStatement read estates; this port leaves them unchanged.

## Desktop defects to correct (explained deviations)

1. **Editing always fails the uniqueness check.** `CheckCodeExist` counts the estate's own row, so saving an existing estate with its unchanged code shows "Estate code is not unique". Fix: exclude the same Id.
2. **Code length.** The form allows 200 characters; the column is varchar(5). Longer codes fail with a raw SQL error. Fix: validate a maximum of 5 (and 255 for the name).
3. **Name uniqueness.** The unique index on the name is not checked, so a duplicate shows a raw SQL error. Fix: check it with a clear message (case-insensitive, as the database collation is).
4. **Lost numbering on stale edit.** The update writes start_no from the open form. If customers were created meanwhile, saving the estate rewinds the counter, and new customers get duplicate house codes. Fix: optimistic check. The update includes the originally loaded values in its WHERE clause; if the row changed, return 409 and ask the user to reload. No schema change.
5. Raw exception text is replaced with safe validation messages.

## Target contract

- Replace the prototype estate store (which uses `app.Estates`) with canonical `dbo.estate` access via Dapper and explicit transactions through the tenant-scoped connection factory. The `app.Estates` table and its data stay untouched; nothing is dropped.
- `GET /api/estates` (`estates.read`): `{ id, code, name, startNo, charges }[]`, ordered by code. The list is small (26), so no paging.
- `GET /api/estates/{id}` (`estates.read`).
- `POST /api/estates` (`estates.write`, CSRF): create.
- `PUT /api/estates/{id}` (`estates.write`, CSRF): update with original values for the concurrency check.
- No delete endpoint, matching the desktop.
- Server-side validation mirrors the desktop order plus fixes 1–3. Trim, upper-case name and code, charges > 0 with 2 decimals, start_no ≥ 1.
- An audit event (`EstateCreated` / `EstateUpdated` with before/after values) is written in the same transaction into `app.AuditEvents`.
- Admin passes without grants; ordinary users need the grants.

## Migration

`database/universal/004_estate_runtime_access.sql` (tenant, additive): `GRANT SELECT, INSERT, UPDATE ON dbo.estate TO app_runtime`. This is for production least privilege only. Development already runs as dbo; startup applies it automatically. No column or table changes.

## UI (M03 UI part, owner-tested)

Module card "Estates" (visible with estates.read or Admin). The list screen scrolls internally and has a filter. A modal dialog handles New/Edit with Save, "Save and add another" and Cancel. There is no outside-click dismissal, and Escape cancels without saving. Save controls are hidden without estates.write. A 409 shows a reload prompt.

## Verification

- **Backend:** focused isolated-database tests for create, edit with unchanged code, duplicate code or name in different case, code > 5 characters, charges ≤ 0, stale start_no → 409, non-admin without a grant → 403, Admin with no grants → OK, audit row written, and tenant A/B isolation.
- **UI:** the owner tests manually against the handoff checklist.

## Owner decisions (18 December 2026)

- **Start No stays fully editable**, as in the desktop: any value ≥ 1 at any time. Only the stale-edit concurrency check (fix 4) protects against overwriting concurrent changes.
- **List filter** matches code or name, case-insensitive.
- **Prototype estate endpoints are replaced.** /api/estates now uses dbo.estate; the prototype estate store code is removed; the app.Estates table and its rows are preserved. Prototype customer/opening-balance endpoints stay until M04/M05.
- **Scope:** backend with internal tests, then the estates UI, then hand over for owner manual testing.
