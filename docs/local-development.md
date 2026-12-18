# Local development and owner manual verification

Current project rules are in AGENTS.md and MODERNIZATION_RULES.md. Do not add automated tests or run existing suites. The owner performs manual runtime/browser/database acceptance, one module at a time. Existing test files and old reports are retained as historical artifacts.

## Current baseline

The workspace has a .NET 10 API/Worker, Dapper persistence and Angular/Tailwind prototype. Development currently connects to the previously added app schema in local SQL Server 2014 database universal. Its Windows-authentication connection is saved in `src/CristoreServicesManagement.Api/appsettings.Development.json`; an environment variable `ConnectionStrings__Application` overrides that value. The desktop repository is a read-only source reference.

The canonical business modules must still be ported from the existing WinForms code/dbo schema. Single-database configuration is not the approved one-URL/database-per-tenant architecture. Admin bypass, tenant routing and the owner-required UI are pending module work; see PROGRESS.md and RECOMMENDED_PHASES.md. Do not automatically remove existing app tables or copy prototype masters/openings into legacy tables.

## Owner startup commands

From the workspace root, in an API terminal:

```powershell
# Use the saved Development connection instead of a stale override.
Remove-Item Env:ConnectionStrings__Application -ErrorAction SilentlyContinue
dotnet run --no-build --project src/CristoreServicesManagement.Api --launch-profile https
```

This starts the existing build. If code has changed, perform a build first; stop/restart your development processes deliberately. Agents must not stop/restart running applications merely to get a build through.

From frontend, in a second terminal:

```powershell
npm start
```

Plain `ng serve` also uses HTTPS and proxy.conf.json through angular.json. Open https://localhost:4200. The local proxy routes `/api` and `/health` to https://localhost:7115. Use trusted local development certificates. The earlier login failure came from plain ng serve running HTTP without this proxy, causing the CSRF endpoint to return HTML instead of JSON; those defaults were corrected.

The existing prototype web username is dev-admin; its generated local password is in ignored secrets/dev-admin-password.txt. Legacy desktop credentials are separate. Do not put passwords or connection secrets in source control, logs or the frontend.

Optional Worker terminal, from workspace root:

```powershell
dotnet run --no-build --project src/CristoreServicesManagement.Worker
```

The current Worker logs heartbeat only. Do not claim durable automation or tenant-isolated jobs are implemented from this skeleton.

## Builds and type checks for implementation work

No builds are required for documentation-only changes. For code changes, use separate temporary output so the running application artifacts need not be overwritten. Example PowerShell commands, used only for the affected projects:

```powershell
dotnet build src/CristoreServicesManagement.Api --artifacts-path "$env:TEMP\UniversalServicesV3-build-check"
dotnet build src/CristoreServicesManagement.Worker --artifacts-path "$env:TEMP\UniversalServicesV3-build-check"
```

From frontend:

```powershell
npx ngc -p tsconfig.app.json --noEmit
npm run build -- --output-path "$env:TEMP\UniversalServicesV3-frontend-build-check"
```

Report actual compiler outcomes. Do not run test suites, browser automation or live SQL experiments as an alternative to the owner's manual testing. Do not claim a manual check passed until the owner reports it.

## Migration handling

All new database updates require new numbered SQL Server 2014-compatible migrations; never change applied scripts or drop existing tables/columns. Separate master/control-plane changes from tenant database changes. Keep migrations pending unless the owner explicitly asks for execution; no startup DDL and no ordinary runtime DDL rights.

Existing deployment history: database/migrations holds the earlier isolated test foundation; database/universal holds the earlier additive app schema in universal with app.SchemaJournal. These are historical baselines, not permission to rebuild business tables or run scripts. Current provisioning/tenant migration layout must be mapped in the tenant-foundation part before adding it. Never run financial transformations or source repairs simply because a schema export exists.

The existing CristoreServicesManagement_Test database may be used when the owner requests isolated manual verification. Do not add/run automated tests or automatically create test records in universal. Existing evidence snapshots, schema exports, deidentified backup and manifests are under ignored evidence/legacy; the original backup contains confidential source data. Keep them private and preserve source financial history.

## Owner manual acceptance

Use MODULE_HANDOFF_TEMPLATE.md and the current module's specific cases. Include normal flow, validation/errors, explicit save/cancel, non-admin denial/Admin access, tenant isolation, no document scrolling and outside-click-safe modal behavior. Handover state is Ready for owner manual testing. Do not proceed to the next module without owner acceptance.

Existing diagnostic URLs for owner use:

- https://localhost:7115/swagger — Development only; cookie login and CSRF support.
- https://localhost:7115/health and /health/live — process liveness.
- https://localhost:7115/health/ready — current configured application's database/schema readiness.

These health checks do not certify full business correctness, tenant isolation or financial reconciliation. Previous local validation observed SQL Server 2014 RTM/TLS 1.0 and an outdated .NET runtime; resolve the documented patch/certificate/runtime and least-privilege deployment requirements before production rollout. See the historical validation report for details.

## M01.1 routing infrastructure checkpoint

The tenant catalog/resolver/context/factory and explicit operator commands are implemented and compiled. See [the M01.1 manual handover](modules/M01.1-routing-handoff.md) for the pending master migration and owner setup/checks. Services are registered in API DI, but existing HTTP login/business routes have not been switched to tenant selection. No public tenant discovery or registration endpoint was added. Full tenant-bound session integration belongs to M01.2 after owner acceptance.

The agent has not run the master migration, registry provisioning or the read-only route command. No automated tests were added/run. Current live processes were not stopped/restarted. The running app still uses its earlier build; the new compiled tool is in the handover's temporary artifacts directory for owner-directed setup. Do not run the business browser suite or old automatic validation commands to accept this part.
