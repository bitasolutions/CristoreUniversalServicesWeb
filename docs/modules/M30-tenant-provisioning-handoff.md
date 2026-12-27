# M30 — Create companies (tenant provisioning) (27 December 2026)

Ready for owner UI testing. No owner acceptance claimed.

Design: `docs/superpowers/specs/2026-12-27-tenant-provisioning-design.md`. Plan: `docs/superpowers/plans/2026-12-27-tenant-provisioning.md`.

## What changed

**Settings › Companies (all)** is visible only to **peter**, after his first password change, in any company. Everyone else, tenant Admins included, does not see the menu item, and the API answers them with 404.
- **The list** shows every company in the master registry: Code, Name, Database, Status (Ready / Setup failed) and Created (EAT).
- **Create company** asks for a company code, a company name and a database name. The database name fills in as `Cristore_<code>` until you change it.
- **One click does it all:**
  1. creates the database (SQL_Latin1_General_CP1_CI_AS, level 120);
  2. builds the desktop tables from the script;
  3. applies every web update (001–028, which also seeds the Admin/User roles and peter);
  4. adds the company details row and the account-numbering row;
  5. switches the company on.
- **The company works at once**, with no restart and no config edit. Sign in with the new code as **peter**, using the usual initial password, then change it.
- **If a step fails,** the company stays switched off, the screen says which step and why, and **Retry setup** (in the dialog or on the row) finishes it. Nothing is ever deleted.
- **Two creates at once** are handled one after the other; a taken code or database name is refused.

**The new-database script:** `database/baseline/000_desktop_schema.sql`, with notes in `database/baseline/README.md`.
- It was generated from KijaniWaste's structure only, with no rows, minus everything the web updates add.
- A test builds a fresh database from it plus updates 001–028 and checks that the structure equals KijaniWaste's. The only differences are its four ad-hoc copy tables, which are left out, and the 028 column, which KijaniWaste gets at its next API start.
- It is only ever run on new databases; existing companies never receive it.
- **Future desktop-table changes** go in as numbered updates (029+), so new and existing companies stay identical. An **Update all databases** page can later run them for every company in the master list.

**Connections:**
- New companies are registered with connection name `TenantTemplate:<code>` and connect through one shared `ConnectionStrings:TenantTemplate` (server and login, no database).
- The database work uses `ConnectionStrings:Provisioning`. Without it, the screen says "Creating companies is not available on this server."
- Both keys were added to your local `appsettings.Development.json`, using the same server and Windows sign-in as TenantOne. That file is never committed.
- Existing companies (tenant-a, tenant-b) keep their own entries.

## Owner test checklist

1. Restart the Development API, then sign in as **peter**. *Settings › Companies (all)* lists tenant-a and tenant-b as Ready.
2. Sign in as another Admin: the menu item is missing, and opening `/platform/companies` goes Home.
3. Create a company, for example code `test-co`, name `Test Company`. The steps tick, then "Created Test Company. Sign in with company code test-co as peter."
4. Sign out, then sign in with company code `test-co` as peter (initial password). You must change the password. After that, Company settings shows "Test Company" and Customers is empty.
5. Add a customer in the new company and confirm it gets an account number.
6. Try the same code again (refused: already used), then a database name with a space (refused).
7. Optional: open the new database in SSMS. You'll find the desktop tables plus the `app` schema, and `app.SchemaJournal` starts with `000_desktop_schema.sql`.

To remove a test company later, a person must do it in SQL Server: delete the database, then the registry row. The app never deletes either.

## Not done / follow-ups

- **Update all databases** page (designed for, not built).
- **Desktop licence rows** (`tbllicense`) are not created; the web app does not use them. If the desktop program must open a new company's database, decide how its licence row is made.
- **Account numbering** starts at the desktop default (1) in a new company.
- **Production** needs a separate SQL login with `CREATE DATABASE` rights for `Provisioning`; the runtime login must not get it.
- **Top menu at 1280 px:** the account name used to overlap "Settings" for Admins. Fixed in the follow-up commit 5c13ba6 (SMS balance): the menu now folds into its Menu button whenever its items do not fit.

## Verification

Full backend suite **414/414 passed** (28 min 42 s). One run left a set of internal test databases; they were dropped (leftover 0).
- New tests:
  - BaselineSchemaTests 3;
  - TenantRoutingTests +2;
  - PlatformAccessTests 2;
  - TenantProvisioningTests 7.
- Strict TypeScript and the Angular development build passed with no warnings.
- Headless browser check with a stubbed API covered:
  - menu visibility for Admin and peter;
  - the list and its EAT times;
  - the default database name;
  - progress, success, failure and Retry setup (in the dialog and on the row);
  - the "not available" message;
  - backdrop clicks not closing the dialog;
  - no page scroll at 1280 and 910 px.
