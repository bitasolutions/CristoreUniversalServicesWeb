# Desktop baseline for new company databases

`000_desktop_schema.sql` creates the desktop business tables, keys, indexes, check constraints, foreign keys, views and procedures in a **new, empty** company database. It contains structure only and no rows.

- Tenant provisioning runs it through `SqlDatabaseMigrator.ApplyBaselineAsync`, which records it in `app.SchemaJournal` as `000_desktop_schema.sql`. The normal tenant migrations `database/universal/001+` then run on top of it, exactly as they do for existing tenants.
- It is **never** applied to an existing tenant. `ApplyBaselineAsync` refuses any database that already has dbo tables without that journal entry.
- Every statement is guarded, so a retry after a partial failure is safe. The whole script runs in one transaction, like every migration.

## How it was generated (27 December 2026)

1. `generate-baseline.sql` reads the catalog of the live desktop database **KijaniWaste**. It uses catalog views only and reads no rows. Command: `sqlcmd -I -y 0 -f 65001 -i generate-baseline.sql -o 000_desktop_schema.sql`.
2. The generator leaves out everything the web migrations create:
   - the 25 web tables;
   - the web columns on `company_details`, `customer`, `monthly_expense`, `mpesa_details` and `tblMpesaApiAuth`;
   - the web indexes `IX_balance_account_year`, `IX_customer_statement_account_billyear`, `IX_paidtoday_transactionno`, `UX_customer_IdNo` and `UX_customer_SystemAccountNo`;
   - `CK_company_details_ReminderDay` and `sms_reminder_replace`.

   These were found by building `evidence/legacy/schema.sql` (the pre-web desktop schema) with and without migrations 001–028 and comparing the two.
3. `expected-dbo-schema.txt` is the schema signature (`tests/CristoreServicesManagement.Tests/SchemaSignature.sql`) of a fresh database built from this baseline plus migrations 001–028. It equals KijaniWaste's own signature, apart from the accepted differences below.

## Accepted differences from KijaniWaste

| Difference | Why |
|---|---|
| Tables `Balances`, `balance060225`, `balance1`, `kijaniCredit` left out | Ad-hoc copies made in that one database; not part of the desktop schema. |
| `company_details.ManualMatchReceipt` present | Added by migration 028, which KijaniWaste receives at its next Development startup. |

Where KijaniWaste and the older `universal` capture disagree, the newer desktop (KijaniWaste) version is used. Examples are `mpesa_details.IsVerified`, `BranchId`, `ProcessingDate` and `customer.contact1 varchar(50)`.

## Changing the desktop schema later

Do not edit `000_desktop_schema.sql` once a company has been created with it; its checksum is journaled. Add a numbered tenant migration (`database/universal/029_…`) instead. New and existing databases then stay identical, and `BaselineThenMigrationsMatchTheDesktopSchema` keeps checking them. Regenerate `expected-dbo-schema.txt` only when a new migration changes the dbo schema on purpose.
