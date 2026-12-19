# Local development and verification

Read AGENTS.md, PROGRESS.md and [the current backend/UI handoff](modules/M01.2-backend-handoff.md). Internal backend tests are authorized on fresh isolated databases. The owner resumes manual testing at the UI boundary. Do not restart apps, change deployed schema or run browser suites merely to verify a build.

## Current backend and deployment prerequisite

The .NET 10 API uses tenant-code login and a protected tenant-bound cookie. Dapper opens connections only through the verified scoped tenant factory. Development configuration is src/CristoreServicesManagement.Api/appsettings.Development.json:

| Connection reference | Local database |
|---|---|
| Master | CristoreServicesManagement_Master |
| TenantOne | universal |
| TenantTwo | CristoreServicesManagement_Test |

The registry maps tenant-a to TenantOne and tenant-b to TenantTwo. Environment variables ConnectionStrings__Master, ConnectionStrings__TenantOne and ConnectionStrings__TenantTwo override those values. ConnectionStrings__Application is no longer an HTTP fallback. Production must supply protected server configuration and least-privilege identities.

**Development startup now applies pending master and active-tenant migrations automatically**, including database/universal/002_web_roles.sql. This supersedes the earlier per-run manual migration requirement; see modules/development-migrator.md. Production still uses explicit operator deployment. Never replay one baseline over the other or edit an applied SQL file. The Development API runs the migrator before serving requests; Production and Worker startup do not run DDL. Existing accounts default to user; select any initial Admin through an authorized audited operation. Legacy dbo.user/passwords and business data are preserved.

The active frontend now sends tenantCode and includes the M02.1 top menu/module hub and shared dialogs. It is ready for the owner's manual checks in modules/M02.1-ui-handoff.md. The old prototype is retained without an active route. Secure web accounts are separate from legacy desktop credentials. The existing local dev-admin password remains in ignored secrets/dev-admin-password.txt; never print it or commit credentials.

## Owner startup

These commands start the normal development outputs. Stop/restart your own development processes deliberately when ready; build while stopped if the normal output is locked.

```powershell
# Workspace root, after configuration and deliberate build; Development applies migrations:
dotnet run --no-build --project src/CristoreServicesManagement.Api --launch-profile https
```

In the frontend folder, a second terminal:

```powershell
npm start
```

Open https://localhost:4200 using trusted development certificates. The Angular defaults use HTTPS and proxy.conf.json; /api and /health go to https://localhost:7115. Plain ng serve has the same configured HTTPS/proxy defaults. The earlier HTTP/no-proxy issue returned HTML from the CSRF URL and was corrected; missing tenantCode is now a separate required UI contract change.

Optional Worker (heartbeat only):

```powershell
dotnet run --no-build --project src/CristoreServicesManagement.Worker
```

No durable tenant jobs or financial dispatch are activated. Do not launch either read-only desktop reference: its startup can upgrade the database.

## Backend build and isolated internal tests

Use separate output to avoid overwriting running binaries. Keep operations using the same output sequential.

```powershell
dotnet build CristoreServicesManagement.slnx --artifacts-path "$env:TEMP\UniversalServicesV3-internal-backend-owner"

# Explicitly authorizes fresh local internal fixture creation; no existing business data is copied.
$env:CRISTORE_INTERNAL_SQL_ADMIN='Server=localhost;Database=master;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
$env:CRISTORE_INTERNAL_SOURCE_ROOT=(Get-Location).Path
dotnet test tests/CristoreServicesManagement.Tests --artifacts-path "$env:TEMP\UniversalServicesV3-internal-backend-owner"
Remove-Item Env:CRISTORE_INTERNAL_SQL_ADMIN,Env:CRISTORE_INTERNAL_SOURCE_ROOT
```

The fixture requires local Windows authentication, creates only new random Internal databases and applies scripts only there. It always drops its own Internal databases when the tests finish (owner rule, 19 December 2026); it never drops any other database, table or column. SQL tests skip without the explicit provisioning variable. Existing CRISTORE_TEST_CONNECTION is no longer used by the regression fixture, preventing accidental test writes to the existing Test database. See PROGRESS.md for measured results and retained fixture sets.

Frontend type/build checks, when UI implementation starts:

```powershell
npx ngc -p tsconfig.app.json --noEmit
npm run build -- --output-path "$env:TEMP\UniversalServicesV3-frontend-build-check"
```

M02.1 frontend compilation/build checks passed; no browser/UI suite was run. Owner acceptance must cover the agreed top navigation/cards, non-dismissible modals, internal scrolling, cancel/error behavior and tenant/permission outcomes.

## API and diagnostics

- POST /api/auth/login: tenantCode, username, password; CSRF required.
- GET /api/auth/csrf: fetch before login and again after successful login.
- GET /api/auth/me: current trusted role, grants and safe tenant identity.
- POST /api/auth/logout: ends this session and audits inside its tenant.
- /swagger: Development only, with CSRF support; use the new tenantCode field.
- /health and /health/live: public liveness, independent of database access.
- /health/ready: master registry/corrected-constraint readiness, not every tenant/business rule.

The existing estate/customer/opening endpoints remain prototypes, not accepted canonical WinForms ports. Trace and port those modules separately against the existing schema. Keep financial migration/posting gated until reconciliation rules are understood. Historical validation/runtime/TLS findings remain in docs/validation.md; an internal pass is not production rollout approval.

## Trusted frontend HTTPS — localhost privacy warning correction

Angular previously generated a separate untrusted Vite certificate despite the Windows account already trusting a valid ASP.NET localhost certificate. The frontend now explicitly uses ignored secrets/https/localhost.pem and localhost.key. No browser warning bypass or global certificate-validation disablement is required.

Run npm start from frontend. Its prestart hook calls tools/Prepare-FrontendHttps.ps1, checks the current developer's existing HTTPS certificate trust and exports that certificate/key into an access-restricted ignored folder. The key remains outside public assets and the development server's allowed source directories. The script does not import or trust any certificate and never prints the key. The hook uses native directory access rules and does not require changing audit privileges or globally changing PowerShell policy.

On a new developer account without a trusted certificate, run dotnet dev-certs https --trust deliberately, then npm start. Direct ng serve/ng s --o uses the same angular.json certificate paths after preparation; on a fresh checkout first run npm start or the preparation script. Do not commit exported certificates/private keys. API connection strings and pending database migrations are unrelated to browser certificate trust.

The targeted frontend server was restarted for the owner's HTTPS repair request. Verification returned HTTP 200 from https://localhost:4200 with normal OS trust/hostname validation and the trusted CN=localhost certificate. No API/database/Worker restart was performed. Reload the browser tab; if it retains the old warning, close that localhost tab and reopen the same URL.
