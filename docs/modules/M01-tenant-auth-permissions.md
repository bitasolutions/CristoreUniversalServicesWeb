# M01 — tenant, authentication and permissions

> Updated owner workflow (18 December 2026): internal backend tests are authorized on isolated databases. Continue verified backend foundation parts; stop for the owner at the UI handoff. Older manual-only gates below are historical where they conflict. See PROGRESS.md and docs/modules/M01.2-backend-plan.md.


Updated: 18 December 2026. Current part: **M01.1 routing infrastructure implemented and compiled — awaiting owner manual setup/testing.** M01.0 source trace below is retained as provenance. See M01.1-routing-handoff.md for the implementation/manual checklist.

Owner instruction: start the work and keep PROGRESS.md clear about current position and next steps. Existing rules still apply: port/reuse, no automated tests, no destructive database operations, pending numbered migrations and one manually accepted part at a time.

## Sources actually inspected

Primary desktop root: D:\project\ServicesProjects\sqlserver\UniversalServices.
Additional desktop root: D:\project\ServicesProjects\sqlserver\UniversalServices-lic.

SHA-256 comparison found identical contents in both roots for these five files:

- Frm/Users/UserLogin.cs
- Frm/Users/User.cs
- Services/Repositories/UserService.cs
- Services/Interfaces/IUserService.cs
- Helpers/CurrentUser.cs

Also read the primary Models/user.cs and Frm/Users/UserList.cs. The primary remains the selected source for these identity flows because no variant difference was found in the five compared files. This does not establish equivalence of the entire repositories or any uninspected licensing implementation.

Salon references read for this part:

- src/SalonSpa.Application/Abstractions/Identity/LoginRequest.cs
- src/SalonSpa.Application/Abstractions/Tenancy/TenantContext.cs
- src/SalonSpa.Infrastructure/Persistence/TenantConnectionResolver.cs
- src/SalonSpa.Api/Middleware/TenantResolutionMiddleware.cs
- src/SalonSpa.Api/Controllers/AuthController.cs
- src/SalonSpa.Application/Users/RoleRules.cs
- frontend/src/app/core/services/auth.service.ts (tenant-code login flow)

Current workspace reviewed: API Program.cs, Contracts/Models.cs, Application/IApplicationStore.cs, SQL store/database guard, foundation migration, frontend API service and Worker heartbeat. Existing exported dbo.user definition was consulted; no live database was queried for this source review.

## Existing desktop flow and reuse decisions

| Source behavior | Modernization treatment |
|---|---|
| Username/password required; user lookup; active-status check; success passes identity to MainApplication | Preserve the workflow and active-account rule; expose via tenant-bound API/session rather than a form callback |
| Models.user maps iduser, username, role, password and status to dbo.user | Retain the existing table/fields/IDs; explicitly map any added security metadata rather than replacing the business schema |
| UserList reads/searches users and opens New/Edit dialogs; User supports save, save-and-new and cancel | Port that interaction in a later bounded user-administration part using shared non-dismissible modals and API authorization |
| Dapper lookup is parameterized | Reuse the parameterized-query approach, cancellation and scoped connections; do not port a global connection string into tenant access |
| Login compares encrypted password values; edit form decrypts the stored password into the UI | Do not port reversible-password comparison/display. Retain legacy data; use approved secure web hashing/reset/linking through additive migrations. No automatic bulk credential conversion |
| Blank-username path admits a privileged synthetic user through a date-derived activation mechanism | Do not port this authentication bypass or generate privileged web users from it |
| CurrentUser is static and initializes/resets role to administrator | Do not port mutable global identity or default-Admin state. Use authenticated request/tenant context with no default privilege |
| No action-level permission model in the traced flow | Add server authorization and UI awareness. Trusted tenant Admin bypasses individual grants; ordinary users need explicit permissions |

The earlier app.Users secure web identities were explicitly requested in this session and remain available. This part must choose an explicit legacy-user link/role mapping where needed; it must not discard dbo.user, assume every old administrator string is an approved web Admin, import decrypted credentials, or create a third duplicate identity store.

## Reuse limits in the salon reference

The salon login request has TenantCode, Username and Password; its frontend normalizes the tenant code and posts it to /api/auth/login. Its tenant context/resolver and role helpers are useful sources for structure.

Important differences to adapt:

- Its TenantConnectionResolver can fall through to a Default connection. This project explicitly forbids that behavior for unknown/missing tenant context. Fail closed rather than opening universal or another tenant by default.
- Its resolver includes schema/provider options and a synchronous wait on registry lookup. This project needs database isolation on SQL Server 2014 and asynchronous request-scoped resolution; do not copy unrelated provider/schema-tenancy behavior.
- Its reference auth controller includes token refresh contracts. Retain this app's reviewed secure cookie/CSRF model rather than copying token storage/refresh endpoints wholesale.
- RoleRules confirms the pattern of Admin permissions coming from role without per-user grants. Adapt only the needed tenant Admin rule; do not import salon permission names, role hierarchy or cross-tenant super-admin rights automatically.

## Current web gaps

1. LoginRequest has only Username/Password. It carries no candidate tenant; SessionView/UserRecord/cookie identity have no tenant binding.
2. API injection constructs the SQL store from one Application connection. The database guard recognizes universal/test by name, not by a tenant registry. A list of allowed names is not tenant isolation.
3. Policies require individual permission claims. UserRecord has no trusted role field; bootstrap assigns all permissions individually. This does not implement the owner's Admin-without-grants requirement.
4. Business prototype queries still use app.Estates/app.Customers/app.OpeningBalances. They are not canonical legacy-module ports and remain outside M01.
5. Worker is heartbeat only. It has no tenant job resolver; do not enable tenant-dependent work until its tenant boundary is explicit.

## Bounded next parts

Only one part should be implemented and handed over at a time.

### M01.1 — tenant registry and database routing (implemented; pending owner checks)

Prepare the master/control-plane tenant catalog contract, server-side connection-reference resolution and request-scoped immutable tenant context. Reuse/adapt the salon abstractions, with no default-tenant fallback. Keep business databases separate and connections server-side. Provisioning/registration, master database name and initial tenant code must be selected explicitly before any live setup; no new database or tenant registration endpoint exists in this workspace yet.

Deliver a small API/data-access change plus new numbered migration scripts where required, all pending owner application. Do not run DDL at startup or auto-clone source data/credentials. No estate/customer/financial changes. Manual handoff must cover known/missing/unknown/inactive tenants, misconfiguration and inability to route to a default database. Do not mark cross-tenant isolation proven until the owner checks two separate tenant databases.

### M01.2 — tenant-bound login and session

Adapt the existing login endpoint rather than creating a competing authentication flow. Proposed contract, subject to the M01.1 catalog decision: candidate tenant code plus username/password; server resolves the database and verifies the account, then binds tenant ID/code, user ID and security stamp into the authenticated session. Keep /api/auth/csrf, /api/auth/me and /api/auth/logout, lockout and secure cookies. Derive actor/tenant from the server session; reject conflicting client tenant selections and inactive tenants. Add company/tenant selection to a typed reactive-form login only after the backend contract exists. Do not change legacy passwords or business tables.

Manual handoff: valid/invalid login, duplicate usernames across tenants, disabled user/tenant, stale session, logout, CSRF and tenant-tampering outcomes. No automated tests.

### M01.3 — trusted role and Admin authorization

Prepare additive role/security metadata or reviewed legacy-user links, preserve existing rows and separate tenant from platform authority. Centralize authorization: active authenticated tenant user AND (trusted tenant Admin OR action grant). Mirror this in frontend guards/actions. Admin must work with zero individual permission grants; never infer Admin from username or a client flag. Non-admin denial, privilege assignment, revocation/disablement and audit behavior require owner manual acceptance.

User/role/permission management screens are a subsequent bounded part using the shared UI patterns; they are not included automatically in a routing-only change.

## Historical M01.0 migration and manual-review status

No new migration has been authored or applied in M01.0. Earlier applied 001 scripts and app objects remain unchanged. No application code, running processes, source databases or test files were modified for this source review. No automated tests/builds were run because this part is documentation/source tracing only.

Current next action: perform the owner manual setup/checks in M01.1-routing-handoff.md. The routing implementation has compiled; its migration is pending. Do not move to M01.2 or another module before owner acceptance.


## M01.1 implementation checkpoint

Registry, immutable context, verified connection factory, explicit operator commands and a pending SQL Server master migration are implemented. The solution build succeeded with zero warnings/errors using temporary output. No automated tests or live SQL were run and no services restarted. HTTP session binding/Admin behavior remain unchanged until the subsequent parts. See M01.1-routing-handoff.md; stop for owner manual setup/results before M01.2.


