# Foundation milestone Implementation Plan

> **Historical execution record; do not execute again.** Current owner instructions require porting existing WinForms code/schema, no added/run automated tests, and owner manual acceptance after each module. AGENTS.md and docs/MODERNIZATION_RULES.md supersede conflicting steps below. Preserve existing tests and database objects.

> **For agentic workers:** Use superpowers:executing-plans to implement this plan task-by-task in this session.

**Goal:** Build the login → estate → customer → audited synthetic opening flow, ready for validation on an isolated SQL Server 2014 database.

**Architecture:** Modular monolith API plus independent Worker, shared application/domain contracts, Dapper persistence, explicit deployment scripts. Angular/Tailwind communicates through same-origin authenticated endpoints.

**Tech Stack:** .NET 10, SQL Server 2014 compatible T-SQL, Dapper, Angular, Tailwind.

**Spec:** docs/foundation-design.md (approved by the user with “continue”).

## Global constraints

- Work exclusively in UniversalServicesV3; desktop repository stays read-only.
- No production writes, financial migration, billing, payments or external dispatch.
- Use synthetic opening inputs only, immutable audited records and separate deployment identity.
- Actual SQL Server 2014 and browser acceptance remain required; absent infrastructure is a reported blocker.

## Task 1: Buildable solution and frontend

Files: global.json, Directory.Build.props, src/*/*.csproj, frontend/*, .gitignore.

- [x] Create net10.0 API, Worker, Domain, Application, Contracts, Infrastructure.SqlServer and database deployment console projects; connect project references without cycles.
- [x] Create Angular standalone application and configure Tailwind and HTTPS development proxy.
- [x] Verify with `dotnet build` and `npm run build` in frontend.

## Task 2: Explicit isolated database deployment

Files: database/migrations/001_foundation.sql, tools/CristoreServicesManagement.Database/*, docs/local-development.md.

- [x] Define users, permissions, estates, customers, immutable opening records and append-only audit with SQL Server 2014 syntax.
- [x] Deploy ordered scripts in transactions under a migration lock; SHA-256 journal rejects modified applied files.
- [x] Require an explicitly named test database, environment connection string and confirmation of isolated use; never create or modify legacy database.
- [x] Add controlled admin bootstrap using an environment password, ASP.NET password hashing and transactional audit.

## Task 3: Identity and customer flow

Files: Domain/Rules.cs, Contracts/Models.cs, Application/IApplicationStore.cs, Infrastructure.SqlServer/SqlApplicationStore.cs, Api/*.

Interfaces: IApplicationStore supplies authentication records, failed/successful login recording, current permissions, estate listing/creation, customer registration and customer opening query. Actor is derived from the cookie, never the body.

- [x] Test required fields, decimal/date bounds and debit/credit/zero fixture handling in tests/CristoreServicesManagement.Tests.
- [x] Implement cookie authentication, CSRF on all unsafe endpoints including login, lockout, per-session permission validation, safe HTTP errors and policies.
- [x] Persist master changes, synthetic opening and audit atomically. Use SQL-generated identities for account allocation and unique constraints for estate codes.
- [x] Add authentication/security HTTP tests with a fake store only for HTTP boundary tests; fake stores do not certify SQL behavior.
- [x] Run `dotnet test`; SQL integration tests require an explicitly configured isolated database.

## Task 4: Angular flow and independent Worker

Files: frontend/src/app/*, frontend/src/styles.css, Worker/Program.cs, Worker/Worker.cs.

- [x] Provide login/logout, permission-aware estates/customer forms, lists and opening/audit details; show safe errors and loading states.
- [x] Worker logs heartbeat independently, honors shutdown and has no financial or messaging executor.
- [x] Run production frontend build and API/Worker smoke checks.

## Task 5: Evidence and handover

Files: database/discovery/*, README.md, docs/local-development.md, docs/validation.md.

- [x] Supply read-only catalog discovery SQL including module definitions, constraints/indexes/triggers, environment metadata and separate msdb job inventory. Keep raw evidence outside source control.
- [x] Document isolated deployment, bootstrap, HTTPS, runtime privileges and exact acceptance commands.
- [x] Record actual checks and unresolved database/financial gates; never claim completed acceptance without database/browser proof.


Execution notes: all implementation steps completed locally. Restore/browser/security evidence is recorded in docs/validation.md. Production configuration, business reconciliation, privacy review and external-writer closure remain explicit gates; there is no deployment or financial posting approval.


