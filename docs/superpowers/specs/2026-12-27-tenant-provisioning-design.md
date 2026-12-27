# Tenant provisioning (Create company) — design

Date: 27 December 2026. Status: approved by the owner (27 December 2026).

## Why

The owner wants new companies created from the web app instead of by hand. Today it takes four manual steps: restore a database in SSMS, add a connection string, insert a row into `platform.Tenants`, then restart the API.

The owner chose to build each database **from a script, not a backup**:
- Future schema changes ship with this app as numbered migrations.
- Every tenant database is listed in the master registry, so a later "Update all databases" page can apply those migrations to all of them.
- There is no backup file on the server for someone to delete or let fall out of date.
- It removes manual work and scales as more companies are added.

## Goals

1. A **Companies** screen lists the registered tenants and has a **Create company** form.
2. Creating a company does everything in one action:
   - creates the SQL Server database;
   - builds the full desktop business schema from a script;
   - applies the web migrations 001 onwards, which seed the Admin/User roles and peter;
   - registers the company in the master and enables it.
3. The new company can be used at once, without an API restart or a config edit.
4. The schema is shaped so that "Update all databases" can be added later with no redesign.

## Non-goals (this round)

- The "Update all databases" page itself. It is designed for here but built later.
- Editing, disabling or deleting tenants.
- Importing data from another company.
- Desktop licence rows (`tbllicense`, `system_code`). The web app does not use them. If the desktop app must also open a new database, that is a separate decision.
- Production rollout. The Development path is built first; production needs a provisioning identity and is covered under Constraints.

## Anti-goals

- No action from an ordinary tenant can reach the master registry or another tenant's database.
- Nothing is ever dropped. A failed creation is left in place and can be retried, never removed automatically.
- No real company data or names go into the schema script.

## Approaches considered

- **A. Owner restores the database first; the screen registers it.** Manual work stays.
- **B. Server restores a template backup.** The backup file can be deleted or go stale, and it duplicates what migrations should own.
- **C. Server builds the database from a script.** Chosen by the owner, for the reasons above. The cost is a one-time baseline script that must match the desktop schema exactly. The build checks it against KijaniWaste.

## Design

### 1. Baseline schema script

- New file `database/baseline/000_desktop_schema.sql`. It contains the desktop business schema only:
  - dbo tables, keys, defaults, check constraints, foreign keys, indexes, stored procedures and views.
  - It includes the columns the desktop `Upgrade/Update001` and `Update002` steps add, so the desktop's own upgrade later finds them already there. Those steps catch their own errors.
- It **excludes** every object the web migrations create. Those are the dbo tables created in 012, 013, 014, 017, 018, 019, 022, 023, 024, 025 and 027, the `app` schema, and the columns added by later migrations. Migrations 001+ then run on top of it, as they do for existing tenants.
- Source: generated once, schema only, from KijaniWaste, then all web-created objects removed. No data is copied.
- Starting rows: the desktop expects a few rows to exist. Each one is written as neutral defaults, with no real names or numbers:
  - one `company_details` row whose name comes from the form;
  - `tblsmssettings`, `tblMpesaApiAuth` and `tblWhatsAppSending` rows if the desktop or web code needs them;
  - `expenses_category` defaults if the desktop ships any.
  - The builder confirms each against the code that reads it.
- Every statement is guarded (`IF OBJECT_ID(...) IS NULL`), so a rerun after a partial failure continues safely.
- It runs **only on databases this screen creates**. It is never run against existing tenants.
- It is embedded the same way as the existing scripts. Its checksum is recorded in the tenant's journal under the name `000_desktop_schema.sql`, so the database's history starts at the baseline.
- **Check test:** build a fresh database from the baseline plus migrations 001–028, then compare its dbo schema (tables, columns, types, nullability, defaults, keys, indexes, procedures, views) with an isolated copy made the way existing tenants were. They must match, apart from a short documented list of accepted differences.

### 2. Who can use it

- Owner decision: peter is the superadmin. That is why he is seeded in every tenant database, and he is the only one who can create tenants.
- The screen and its API are allowed only when **both** of these hold, in whichever company peter signed in to:
  - the account is the protected administrator (`IsProtectedAdministrator`, re-read from the tenant database on each request, not trusted from the cookie);
  - the account has no password change pending.
- Everyone else, including tenant Admins, gets 404 from the API, and the menu item is hidden.

### 3. Connections without editing config

- A new server-only setting `ConnectionStrings:TenantTemplate` holds the server and login, without a database name.
- A tenant whose `ConnectionName` is `TenantTemplate` connects with that template plus its registered `DatabaseName`. The existing server-name and database-name checks still run on every connection.
- Existing tenants keep their named connection strings, so nothing changes for KijaniWaste or Test.

### 4. Creating a company (server steps)

The request carries a company code, a company name and a database name. The database name defaults to `Cristore_<code>` and can be changed. Only letters, digits and `_` are allowed.

1. Validate:
   - the code follows the registry rule (lowercase letters, digits, `-`, `_`) and isn't already taken;
   - the database name isn't taken on the server or in the registry, isn't a system name, and isn't the master database.
2. Insert the `platform.Tenants` row with **Enabled = 0**, ConnectionName = `TenantTemplate` and the server's real name. The existing audit trigger records it.
3. Run `CREATE DATABASE`, using a dedicated `ConnectionStrings:Provisioning` identity. In Development that is your Windows login. The database uses the same collation and compatibility level as existing tenants (SQL_Latin1_General_CP1_CI_AS, level 120).
4. Run the baseline, then the normal tenant migrator (001+), through the same code path that Development startup uses.
5. Set Enabled = 1 and return the result: company code, database name, and "Sign in as peter with the initial password".

- An app lock serializes all creations.
- If a step fails, the row stays disabled and the screen shows which step failed. **Retry setup** reruns steps 3–5; each is safe to repeat. Nothing is dropped.
- These steps take a few seconds. The form shows progress ("Creating database… Building tables… Applying updates…") and blocks double-submission.

### 5. Screen

- Top menu: **Platform › Companies**, visible only to the platform peter.
- A table shows Code, Name, Database, Status (Ready / Setup failed) and Created (EAT), with Retry setup on failed rows.
- **Create company** opens a modal form with Company code, Company name and Database name, plus Create and Cancel.
- The usual rules apply: no outside-click dismissal and no page scroll.

### 6. Later: Update all databases

- Not built now. It will read every enabled tenant from the master and run the same migrator on each, showing per-database results.
- Future desktop-schema changes go in as numbered migrations (029+). New and existing databases then stay identical.

## Constraints

- SQL Server 2014 (12.0), .NET 10, Dapper, Angular/Tailwind, per the project rules.
- Only additive migrations. The applied scripts 001–028 are not edited.
- Master DDL is not involved: `platform.Tenants` already has every column needed.
- **Production:** the provisioning identity needs `CREATE DATABASE` rights and is configured separately from the runtime identity. If `ConnectionStrings:Provisioning` is missing, the screen says "Creating companies is not available on this server" and does nothing.
- Tests run on isolated `CristoreServicesManagement_Internal_*` databases. Test-created tenant databases also use that prefix, so the existing cleanup can drop them.

## Left to the builder

- The exact way to generate the baseline (a schema script from KijaniWaste, then trimmed), and the accepted-differences list.
- Which starting rows the desktop and web code actually need, confirmed from their readers.
- How progress reaches the screen: a single request with steps returned, or polling.
- Naming of the endpoints and service classes, following the existing patterns.
