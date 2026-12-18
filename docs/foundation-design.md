# Foundation and first milestone — proposed design

> **Historical foundation design, superseded by the current porting approach.** Follow AGENTS.md, docs/MODERNIZATION_RULES.md, docs/UI_RULES.md, PROGRESS.md and docs/RECOMMENDED_PHASES.md. The owner requires a module-by-module port of existing WinForms code/schema, no added/run automated tests and owner manual acceptance. Earlier replacement-schema proposals and execution notes below are historical, not new implementation authority. Preserve existing objects; no destructive cleanup.

Status: approved by the user with “continue”; first milestone implemented and locally validated. See validation.md for evidence and limits. Workspace: D:\project\ServicesProjects\sqlserver\UniversalServicesV3. The desktop repository remains read-only.

## Approach

Use the modular monolith already proposed in Modernization-plan.md: one API and an independently hosted Worker, sharing domain/application behavior and Dapper persistence. This keeps database transactions local and permits unattended processing later. Microservices introduce distributed transactions and deployment overhead without a demonstrated need; transplanting desktop services carries UI and startup side effects into the server. Neither alternative is proposed.

## Structure and boundaries

- src/CristoreServicesManagement.Api: HTTP endpoints, authentication, authorization, CSRF, validation and problem responses.
- src/CristoreServicesManagement.Worker: independent .NET 10 host with cancellation, configuration and health logging; no billing, payment or message consumer enabled yet.
- src/CristoreServicesManagement.Domain: estate/customer concepts and invariant rules, without HTTP or database dependencies.
- src/CristoreServicesManagement.Application: commands, queries, permission names and persistence/clock/actor contracts.
- src/CristoreServicesManagement.Infrastructure.SqlServer: parameterized Dapper repositories, explicit transactions and custom identity persistence. No EF.
- src/CristoreServicesManagement.Contracts: API request/response contracts.
- frontend: Angular with Tailwind, login, estates and customer screens, customer opening-balance/audit view.
- database: ordered SQL Server 2014-compatible scripts and checksum journal, run explicitly with a deployment identity. API and Worker never execute schema upgrades at startup.
- tests: domain tests, HTTP/security tests and integration tests against an explicitly configured isolated SQL Server database.

Defer integration adapters until their contracts are needed and evidenced. ApiWap is excluded. Package versions will be selected and verified during foundation implementation; installed .NET SDK is 10.0.404 and Node is 24.22.0.

## Login and permissions

Use local identities stored through Dapper, ASP.NET password hashing, secure HttpOnly same-origin cookies, CSRF protection, bounded sessions and login throttling/lockout. Disabled accounts and permission changes must take effect through server session validation. Bootstrap the first administrator explicitly using server-side secrets; ship no default password or alternate privileged login.

First permissions: estates.read/write, customers.read/write, opening-balances.read and users.manage. Audit authentication/account administration and business changes using the authenticated actor. Never accept actor or permission authority from request data. Estate-level access restrictions require a business decision; do not infer tenancy from the desktop model.

## First business flow

Create an estate with unique code/name and positive default charge. Register a customer against an existing estate, with an atomic account allocation, explicit billing start date and validated profile. Preserve source contact text separately from normalization. Require no M-Pesa alias merely for a test customer.

An opening-balance example uses explicit decimal amount, business date, currency, reason and provenance. For this milestone, use synthetic fixtures only; allow a zero opening by default. Record the opening and its audit event in the customer-creation transaction and expose a read-only view. Define the fixture sign convention explicitly in tests: positive is amount owed, negative is customer credit. This is provisional test semantics pending legacy evidence, not a migration rule. Do not expose an opening edit/post endpoint, balance recalculation or migration action.

Persist actor, UTC timestamp, request correlation and relevant before/after data in audit events. Runtime permissions must prevent updating/deleting audit/opening records; write audit entries transactionally with the corresponding command. Database administrators remain an operational trust boundary.

## Database and failures

Use a new isolated application test database and a separate read-only evidence restore. Parameterize all SQL; enforce foreign keys, unique codes/accounts and supported constraints. Use decimal amounts, date business dates and datetime2 UTC instants. Confirm currency/precision against evidence before any financial import. Use SQL Server 2014 syntax and test the actual driver/TLS/server combination.

Return validation problems for bad input, 401/403 for identity/permission failures, 409 for uniqueness/concurrency conflicts and safe correlated errors for infrastructure failures. Customer creation and opening/audit writes either all commit or all roll back. Runtime database accounts have no DDL rights.

## Acceptance

Prove login/logout, CSRF rejection, lockout, disabled-user denial and permission denial through HTTP tests. Prove unique estate/account allocation and transaction rollback with real SQL integration tests. Verify clean and repeat migration execution and checksum rejection of altered scripts.

Run a browser flow against the isolated test database: administrator login → estate creation → customer registration → opening amount, business date, provenance and actor visible. Verify persisted audit evidence, including positive, zero and credit fixtures; a restricted user cannot write masters. Start/stop the API independently from the Worker and verify Worker health continues. A newer SQL Server alone cannot certify SQL Server 2014 compatibility.

Report missing database/browser validation as blocked; never label scaffolding as a completed milestone. Billing, payments, financial migration and external dispatch remain gated.


## Subsequent approved connection decision

The user selected a new app schema alongside existing dbo tables in universal, with secure web accounts. Current Development defaults target universal; the additive schema has been deployed and web login verified. The original isolated test database remains mandatory for automated business-write tests. No legacy financial data or desktop credentials are migrated. See docs/validation.md for the diagnosed frontend HTTPS/proxy issue and verification.

