> Latest owner instruction: seed Admin/User roles and one protected peter administrator per tenant through migration initialization, including future tenants. Peter must change his password on first login, is visible only to himself, may change only his own password, and has a permanent Admin role. This explicit seed supersedes older no-account-seeding wording. Never reset his password on replay.

# Modernization rules and delivery workflow

> Latest owner instruction: run migrations automatically when the API starts in Development and reuse/adapt the salon migrator. This explicitly authorizes Development startup schema upgrades, superseding older no-startup-DDL/pending-approval wording for that environment. Keep production and Worker startup DDL disabled, preserve numbered scripts/checksums and tenant database isolation, and never auto-promote or seed accounts.


> Current owner instruction (18 December 2026): internal backend tests are authorized. Continue backend foundation parts after successful internal verification; the owner resumes manual testing at the UI handoff. Use isolated test databases, preserve existing business data and do not apply pending migrations to deployed databases or restart services merely for verification. This instruction supersedes older manual-only test/gate wording below; UI acceptance remains with the owner.

Owner decisions recorded 18 December 2026. These govern Codex, Claude Code and any other agent in this workspace. They supersede conflicting earlier proposals and external reference instructions. They record intended behavior; they do not claim that the current prototype already implements it.

## 1. Modernization boundary

The WinForms application is the source implementation. Its working workflows, C# models, repositories, SQL, stored procedures and business rules are ported largely as they are. Angular replaces the UI; API/Worker hosts expose the reusable implementation. Refactor desktop-control dependencies only where necessary. Do not invent a replacement domain/schema or silently redesign financial rules.

The desktop repositories and salon project remain read-only references. The primary desktop source is `D:\project\ServicesProjects\sqlserver\UniversalServices`; an additional owner-specified reference is `D:\project\ServicesProjects\sqlserver\UniversalServices-lic`. Compare their relevant module code and record the chosen source/differences; neither reference is permission to silently replace the baseline or import new business/licensing rules. Do not execute either desktop application or its startup/upgrades. Work only in UniversalServicesV3.

The existing tenant business schema remains canonical. Current `app.*` estate/customer/opening prototypes are historical work to review during module mapping, not an instruction to abandon existing dbo tables. Retain all existing tables/columns, including earlier prototype additions. Security, permissions, tenant resolution and audit are approved areas for necessary additive changes.

Keep SQL Server 2014-compatible SQL and validate chosen driver behavior against the actual environment. Use Dapper and explicit transactions; no EF migrations. ApiWap remains excluded. Do not introduce unrelated salon/hotel/stock/commission functionality.

## 2. Module workflow and owner gate

1. **Read the checkpoint.** Inspect current files and the owner's latest instructions. Check existing work before editing; do not overwrite another session's changes.
2. **Trace one module.** Read its WinForms form/designer, event handlers, validation, service/repository/model code and all relevant SQL/procedures/triggers/jobs. Trace actual save/cancel/error behavior and permissions needed. Do not infer implementation from screenshots or the plan alone.
3. **Write a bounded port plan.** List source files and reusable methods, source-to-target mapping, intended API/UI contracts, minimal changes and reasons, dependencies, master/tenant migrations and manual acceptance criteria. Identify missing backend contracts before building UI; do not invent endpoint URLs.
4. **Implement that part only.** Preserve established behavior/contracts unless a defect, security issue or requested change requires an explained correction. Do not take on another independent module or broad refactor.
5. **Compile.** Run the applicable builds/type checks using separate temporary outputs when a running application would otherwise lock artifacts. Run focused authorized backend tests with fresh isolated data. No application restarts or experiments on deployed business data.
6. **Handover.** Update PROGRESS.md and the module note. Report changed files, build/type-check outcome, migration names/scope and whether pending/applied, manual setup and exact owner verification steps, expected behavior and remaining issues.
7. **Gate.** Backend parts may continue after successful internal verification under the current owner instruction. Stop at the UI handoff; the owner manually accepts UI/business modules. A build/test pass is not owner acceptance.

For documentation-only work, review document consistency instead of building or testing the application. An explicit owner request may narrow, expand or combine a phase; record it instead of assuming such permission.

## 3. Internal backend verification and owner UI acceptance

The owner authorized internal backend tests on 18 December 2026 and will resume manual testing at the UI handoff. Add/run focused unit and integration checks for each backend part, using fresh isolated synthetic databases for SQL writes. Existing business databases and evidence snapshots are not automated test targets. Preserve existing useful tests and distinguish current results from historical reports.

Verify a bounded backend part before progressing to its next dependency. Record actual build/test results, failed checks and corrections. Internal success is not owner manual acceptance or financial reconciliation approval. Browser/UI suites are outside this authorization. At the UI boundary, provide the owner's concrete manual checks and complete/accept each UI or business module before advancing.

Tests may create fresh, explicitly named internal databases and apply pending migrations there. They do not authorize applying pending migrations to deployed databases, erasing fixtures/history, changing reference repositories, restarting running applications or committing/pushing work. Owner rule (19 December 2026): isolated test databases (`CristoreServicesManagement_Internal_<12 hex>_Master|A|B`) are always deleted when the tests finish, including after a failed setup. Only those exact names may be dropped.

## 4. Additive database evolution

- Use the existing business tables, identifiers, relationships and procedure contracts. Do not create duplicate customer/estate/ledger models just to match a new architecture.
- Every schema/procedure/view change is a new numbered migration. Never edit, reorder, replace or delete an applied migration. Use the next migration for a correction.
- Never drop tables or columns. Never truncate or erase business data/history to solve compatibility problems. Add a new table/column when the existing structure cannot safely support the requirement; keep the existing structure/data available.
- Prefer compatible defaults, nullability, backfills and indexes only where needed for this module. Explain their effects, deployment sequence and compatibility with the desktop application. No bulk historical rewriting, inferred financial corrections or automatic replay of old jobs/messages.
- Keep master/control-plane migrations separate from tenant migrations. Each database tracks its own applied versions/checksums and failures. Prepare scripts for SQL Server only; salon rules for PostgreSQL/MySQL do not extend this project's scope.
- The owner explicitly authorized Development API startup migrations: apply master, then active tenant upgrades before serving requests. Other environments require explicit operator deployment; Production and Worker startup never run DDL. Preserve independent journals, checksums, locks, tenant validation and least-privilege production runtime access.
- A rollback/recovery plan must preserve data and all newly added objects. Do not generate destructive down-migrations that drop tables/columns.

## 5. Database-per-tenant architecture

Approved change: **one public application URL; each tenant has its own isolated database**. Tenant selection/resolution happens through the login/onboarding flow, not a separate deployed application URL per tenant. Inspect the salon tenant/auth flow and actual backend contracts before choosing request fields or routes.

- A server-controlled tenant registry/configuration resolves a validated tenant identifier to its database connection. Registry/control-plane configuration is separate from tenant business records; the exact schema belongs to the tenant-foundation module.
- Do not accept database names, SQL server credentials, connection strings, role authority or tenant membership from browser payloads as trusted values.
- Resolve tenant context before opening tenant data access. Bind the authenticated identity/session to that tenant and validate it on each request. Never fall back to a default universal connection for a missing/unknown/inactive tenant.
- A login selection/header can identify a candidate tenant; it is not proof of authorization. Changing it must not redirect an authenticated session into another tenant. Tenant switching requires an explicitly authenticated, authorized flow.
- Keep connection factories, transactions, caches, exported files, report downloads, idempotency keys, job state, queues and background work scoped to the validated tenant. Do not retain mutable current-tenant state in a singleton. Never reuse one tenant's connection/transaction for another.
- Worker jobs carry explicit server-validated tenant ownership. Scope leases, retries, deduplication and operational records accordingly. Do not dispatch another tenant's work using a default database.
- Treat migration/provisioning/restore failures as unavailable for the affected tenant; do not leak or route to another database. Do not auto-clone production secrets, credentials, message queues or customer recipients into a new tenant.
- Keep tenant Admin within its tenant. Cross-tenant platform operations, if later required, need a separate explicitly approved authority model.
- Current single-database Development configuration is not an implementation of this tenant architecture. Do not mark tenancy complete until the owner manually verifies isolation scenarios.

## 6. Permissions and security

The desktop application has no sufficient permission model; introduce one as an approved additive change, preserving its workflows. For non-admins, enforce each protected action in the API and expose only permitted navigation/actions in the UI. Route guards and hidden buttons are not server authorization.

**Admin has full functional access within the authenticated tenant without individual permission rows.** The central authorization decision is conceptually `authenticated active tenant user AND (trusted Admin role OR granted action permission)`. Admin receives new module capabilities automatically. Do not hardcode a privileged username or accept an Admin flag from the request. Privilege assignment and account/role administration must be server-authorized and audited.

Admin does not bypass tenant isolation, disabled-account/tenant checks, CSRF, input validation, transaction constraints, audit recording or financial integrity. Full access does not activate unfinished/unapproved financial modules or create implicit platform/cross-tenant rights.

Apply security during porting: salted password hashing and controlled credential migration/reset; HTTPS and secure HttpOnly cookies/CSRF for this same-origin app; lockout/rate limiting; parameterized SQL; explicit transactions; least-privilege runtime credentials; server-derived actor/tenant/role; bounded inputs/imports; safe error responses and secret-safe logs. No fixed default passwords, alternate privileged logins, browser-trusted permissions or long-lived secrets/tokens copied into browser storage. Store connection secrets only server-side.

Audit role/permission changes, administrative actions and financially relevant mutations with tenant, actor, time, reason where required and correlation/provenance. Preserve original financial history; explain any security-related deviation from copied desktop code.

## 7. Frontend contract

Use Angular and Tailwind. See UI_RULES.md and the copied owner reference images. One compact horizontal menu with dropdowns, a module-card hub, compact internally scrolling lists, modal create/edit/details and application message/confirmation dialogs. No sidebar, no full-page entry forms and no document scroll. Outside clicks never dismiss a modal. Provide keyboard-accessible explicit actions and cancel-without-saving behavior.

Adopt reusable salon components only after inspecting their dependencies and adapting conflicting behavior. Angular services own HTTP calls; use typed DTOs, reactive forms, validation, centralized API/network/401/403 handling and auth/permission guards. Use configuration for API base URLs; the tenant server contract must be implemented before its client integration. Never invent data/totals or show nonfunctional controls.

## 8. Source and rule precedence

Sources: current owner instructions and UI examples; root AGENTS.md/CLAUDE.md; this document; UI_RULES.md; PROGRESS.md; current module port note. The earlier Modernization-plan.md and foundation artifacts contain valuable source findings but their replacement-schema and automated-test recommendations are superseded.

The salon reference contributes relevant engineering/UI patterns only. Do not import its sidebar, backdrop-close behavior, client token-storage model, unrelated business rules, three-provider migration requirement, exact deployment paths or old phase approvals. REFERENCE_REUSE.md records the reviewed files and conflicts. Do not modify that reference project.
