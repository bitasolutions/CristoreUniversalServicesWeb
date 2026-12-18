# Validation — 18 December 2026

> **Historical prototype validation.** Recorded before the owner manual-testing rule. Do not add/run automated tests based on this report. Earlier passes do not establish owner acceptance of a modernized module, the required UI, Admin bypass or tenant isolation. Follow AGENTS.md and docs/MODERNIZATION_RULES.md.

## Verified locally

| Check | Result |
|---|---|
| .NET solution build | Passed with zero warnings/errors |
| .NET tests | 28 passed, zero failed, zero skipped, including actual SQL Server 2014 integration tests |
| Angular production build | Passed; approximately 315 kB initial bundle |
| npm package audit during dependency install | Zero reported vulnerabilities |
| First migration on empty isolated database | Applied successfully |
| Repeat migration | Existing checksum verified; no replay |
| Modified applied migration | Rejected by checksum guard as expected; no schema change |
| Browser milestone | Headless Microsoft Edge: login → estate → customer → audited opening → logout passed |
| Session security | Anonymous access, missing login CSRF, permission revocation, disabled-user denial and five-failure lockout passed |
| Financial fixture boundary | Positive, zero and credit examples persist with synthetic provenance; no legacy import/posting endpoints |
| Transaction/concurrency | Audit failure rolls back customer/opening; concurrent account allocation remains unique; duplicate estate code rejected |
| Audit/opening protection | Runtime database role cannot update/delete either table |
| Worker independence | Heartbeats continued for multiple intervals while API was stopped and no logged-in browser was needed |
| Legacy capture | 51 tables, 11 procedures, 3 views and 7 server SQL Agent jobs exported; zero source user triggers or foreign keys |
| Evidence integrity | COPY_ONLY source backup verified/restored; sanitized database CHECKDB passed; sanitized checksum backup verified/restored; restored CHECKDB passed |
| Restored data checks | All 51 row counts and decimal/numeric/money/float aggregates match report; 119,316 customer-linked statement rows preserved |
| Targeted redaction checks | Zero unchanged nonblank customer names or original message bodies in restored sanitized database |

Tests run against `CristoreServicesManagement_Test` on local SQL Server 2014 Enterprise 12.0.2000.8. Browser testing creates retained synthetic records. The milestone browser test writes its screenshot to ignored `frontend/test-results/milestone.png` when run. Evidence and SHA-256 manifest are in ignored `evidence/legacy`.

## Practical limits and outstanding work

This is a locally validated first milestone, not deployment or financial migration approval. Customer fields and synthetic opening precision/currency are provisional. User administration/password reset, estate-level access rules, full paging/search, durable job execution, billing, collections and notifications remain later work.

The local SQL Server RTM instance negotiated TLS 1.0. The developer Windows principal has elevated database rights; production must use a restricted principal and a patched TLS/certificate configuration. The installed .NET runtime is 10.0.15 and must be patched to at least 10.0.16 before deployment; the affected NuGet transitive package was upgraded independently.

The sanitized dataset retains original dates, financial histories and internal numeric IDs, so custodian review is required before external sharing. Tokenization removes raw parsing/matching examples; obtain separate reviewed synthetic/raw-contract fixtures for M-Pesa parser testing. No claim of complete privacy anonymization or financial reconciliation approval is made.

No legacy application data was changed. COPY_ONLY backup produced normal msdb backup metadata. No legacy procedure or scheduled job was executed, and no provider messages were sent. Source exception counts and procedure defects are documented in database-findings.md. Windows task filtering cannot establish that no remote/external writers exist.

## Swagger and health endpoint update

Swagger UI/schema are available in Development at `/swagger` and `/swagger/v1/swagger.json`. Added anonymous `/health` (liveness) and `/health/ready` (database/schema readiness); preserved `/health/live`. Readiness returns 503 safely for unavailable/unconfigured dependencies, without exposing SQL/connection details. The three live health URLs returned 200 against the isolated SQL Server 2014 database.

All 21 .NET tests passed, including Production Swagger exclusion, generated schema route coverage, healthy readiness, and liveness/readiness behavior without a database. The dedicated Edge browser test passed Swagger rendering plus cookie login, authenticated access, readiness and CSRF-protected logout using Swagger's own request interceptor. The interceptor handles schema fetches with an omitted HTTP method as GET.

## Frontend login incident and approved universal connection

Observed failing process: `ng s --o` served port 4200 over HTTP with no API proxy. HTTPS navigation failed, while HTTP `/api/auth/csrf` returned Angular HTML (`text/html`) with status 200. The direct API login using the generated administrator secret succeeded with six permissions, so the account/password/database login was not the cause.

Fix: Angular serve defaults now specify HTTPS and proxy.conf.json. Starting plain `ng serve` was verified to serve https://localhost:4200 and return JSON through `/api/auth/csrf`. The focused browser sign-in regression passed login, secure HttpOnly session cookie, no displayed error, and logout before any database change.

After this check, the user's approved additive app-schema setup was applied to universal. A fresh COPY_ONLY backup was taken. Added app.Users, UserPermissions, Estates, Customers, OpeningBalances, AuditEvents and SchemaJournal, plus the app_runtime role. Created the secure web administrator using the local generated secret; no legacy credential import. All 51 legacy dbo table counts remained unchanged. No test customers, estates or opening rows were copied or created in universal during verification.

Development now uses the saved Windows-authentication universal connection in appsettings.Development.json. Runtime/health guards allow universal or the isolated test database, and reject system/evidence databases. SQL integration tests still run only against CristoreServicesManagement_Test: 28 passed with zero failures/skips. Frontend production build passed. Focused browser login and Swagger checks passed against universal, with login/logout audit recorded in app.AuditEvents and healthy readiness. Financial migration/posting and legacy data mapping remain gated.

