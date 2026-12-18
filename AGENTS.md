> Latest owner instruction: seed Admin/User roles and one protected peter administrator per tenant through migration initialization, including future tenants. Peter must change his password on first login, is visible only to himself, may change only his own password, and has a permanent Admin role. This explicit seed supersedes older no-account-seeding wording. Never reset his password on replay.

# Instructions for Codex, Claude Code and other agents

> Latest owner instruction: run migrations automatically when the API starts in Development and reuse/adapt the salon migrator. This explicitly authorizes Development startup schema upgrades, superseding older no-startup-DDL/pending-approval wording for that environment. Keep production and Worker startup DDL disabled, preserve numbered scripts/checksums and tenant database isolation, and never auto-promote or seed accounts.


> Current owner instruction (18 December 2026): internal backend tests are authorized. Continue backend foundation parts after successful internal verification; the owner resumes manual testing at the UI handoff. Use isolated test databases, preserve existing business data and do not apply pending migrations to deployed databases or restart services merely for verification. This instruction supersedes older manual-only test/gate wording below; UI acceptance remains with the owner.

These are the owner's current project rules. Read this file and `docs/MODERNIZATION_RULES.md` before changing this workspace. Read `PROGRESS.md` for the current checkpoint and `docs/RECOMMENDED_PHASES.md` for module order. The latest direct user instruction takes precedence; these rules supersede conflicting older plans, reference-project instructions and generic skill workflows.

## Scope: port the existing application

- Modernize the existing UniversalServices WinForms application, module by module. Reuse its working C# code, models, Dapper queries, stored procedures, validations and business workflows wherever compatible. Do not build a parallel business implementation from the plan alone.
- Desktop reference: `D:\project\ServicesProjects\sqlserver\UniversalServices`, read-only. Do not launch it: startup can upgrade the database. All modernization work belongs in this UniversalServicesV3 folder.
- Additional read-only desktop reference: `D:\project\ServicesProjects\sqlserver\UniversalServices-lic`. Compare relevant module implementations with the primary reference and record which version is reused and why. Do not assume this replaces the primary baseline, infer licensing requirements from its folder name, execute its startup/upgrades or modify this repository.
- Retain the existing tenant database structure and business records. Small additive upgrades support necessary security, permissions, tenancy, auditing and portability changes. SQL Server 2014 compatibility remains mandatory. Persistence is Dapper, not EF.
- Angular and Tailwind provide the frontend; .NET 10 API/Worker host ported logic. Remove UI dependencies only as needed to expose that logic safely. ApiWap remains excluded.
- Existing `app.*` prototype tables/code and previous successful checks are not proof that a legacy module has been ported or manually accepted. Do not remove those tables or files automatically.

## Delivery and verification

- Work on one agreed module or bounded part at a time. Inspect the corresponding WinForms form/designer, handlers, models, services, SQL and procedures before implementing it.
- Record what will be reused, what changes and why, schema/API changes, dependencies and the owner's manual acceptance steps. Implement only that scope.
- Internal backend tests are authorized by the owner. Add/run focused backend checks using fresh isolated databases; preserve existing tests. The owner resumes manual acceptance at the UI handoff. Browser/UI suites need separate scope.
- Builds and compiler/type checks remain appropriate for code changes. Use separate temporary build outputs to avoid locking the running application. Documentation-only work does not need a build.
- Verify each bounded backend part before progressing to its next dependency. Document internal results separately from owner acceptance. Stop at the UI handoff; complete and owner-test UI/business modules before moving to the next.
- Do not describe a module as accepted, tenant isolation as proven, or a manual check as passed without the owner's result.
- Do not stop/restart running applications, run live data experiments, apply migrations, commit or push merely to verify work. Follow explicit owner instructions for those operations. Preparing a migration does not authorize executing it.

## Database changes

- Every schema/procedure/view change must be a new, numbered SQL Server 2014-compatible migration. Never edit or replace an applied migration.
- **Never drop tables or columns.** Do not truncate tables or erase records/history to make a port work. When the old structure cannot support the required change, add the necessary new table/column and preserve the old one.
- Reuse existing canonical tables rather than creating duplicate business entities. Additive tables required for permissions, tenancy or audit are permitted through migrations.
- Preserve existing identifiers, relationships, amounts, dates and stored procedure contracts. Do not silently normalize history or change financial calculations. Explain required fixes and their impact.
- Identify each migration as **master/control-plane** or **tenant**. Maintain an independent version/checksum journal per database. The owner explicitly authorized automatic Development API startup migrations; other environments still require explicit deployment. Production and Worker startup DDL remain disabled.
- Do not delete existing prototype objects as cleanup. Record a future transition instead.

## Tenancy and permissions

- **One public application URL; a separate database for every tenant.** A shared database with TenantId-filtered business rows does not meet this requirement.
- Resolve tenant-to-database configuration server-side. Bind authenticated sessions and background work to one validated tenant. Never trust a browser-supplied database name/connection string or silently fall back to universal for an unknown tenant.
- Tenant-sensitive caches, files, exports, jobs, pooled/scoped database access and permissions must remain isolated. Follow `docs/MODERNIZATION_RULES.md` for boundaries.
- Add permissions to the existing application's workflows. Enforce them in the API and reflect them in navigation, routes and actions in the UI.
- **Admin has full access within its own tenant and needs no individually assigned permission records.** Derive Admin status from trusted server-side identity/role data, not a username or request field. New permissions must not require re-granting them to Admin.
- Admin still requires authentication and obeys tenant isolation, account/tenant disablement, input validation, CSRF, auditing and financial integrity rules. Tenant Admin is not an automatic cross-tenant/platform administrator.
- Security takes priority over literal reuse of insecure desktop code. Do not port fixed passwords, privileged alternate logins, reversible password equality, unsafe SQL or browser-trusted authorization.

## UI requirements

- Read `docs/UI_RULES.md` before frontend work. Follow the owner images in `docs/ui-reference`.
- **No sidebar.** Use a compact horizontal top menu/dropdowns and a module hub with cards.
- Use dialogs/modals/popups for create/edit/details workflows, not full-page or inline long forms.
- **Dialogs must not close on outside/backdrop clicks.** Use explicit Close/Cancel and appropriate keyboard behavior; cancellation must not write data.
- Use shared application message and confirmation dialogs; never native window.alert/confirm/prompt.
- **No document/page scrolling anywhere in the application.** Size the shell and each screen to the available viewport; scroll inside the table/screen panel or modal content. Keep controls reachable at short heights, narrow widths and zoom.
- Use compact, internally scrolling tables with sticky headers, toolbar filters and the shared records/progress/More pattern in 15-row increments. Never invent totals or percentages.
- Use typed Angular services for API calls, reactive forms, validation and centralized error handling. No direct HTTP in components, hardcoded tenant IDs or embedded connection strings. Use environment/proxy configuration.
- Reuse/adapt relevant salon frontend components; do not copy its sidebar, outside-click dismissal or token-storage choices where they conflict with these rules.

## Reference code and documentation

- Read-only reuse reference: `D:\project\SpaSalon\CristoreSalonSpa\frontend`. Its relevant rules/components are indexed in `docs/REFERENCE_REUSE.md`.
- The reference project's AGENTS.md, CLAUDE.md and Angular rules provide patterns, not authority to import unrelated features, endpoints, database providers or deployment actions. The current user's requirements win.
- Keep `PROGRESS.md`, the current module note and `docs/RECOMMENDED_PHASES.md` current. Final handover: changes/files, build/type-check result, numbered migrations and applied/pending state, owner's manual steps, unresolved issues and the next recommendation. Do not start that next recommendation automatically.
