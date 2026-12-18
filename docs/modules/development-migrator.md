> Latest owner change: tenant migration 003 now seeds the protected peter administrator and Admin/User roles. Earlier no-seed/zero-user results below describe the previous version. See protected-tenant-administrator.md.

# Development startup migrator

Owner instruction: “in dev run migration when app runs” and reuse the previous migrator in D:\project\SpaSalon\CristoreSalonSpa. This explicitly supersedes the old no-startup-DDL and pending-approval gates for Development API startup. Production and Worker startup migrations stay disabled.

Inspected salon Infrastructure/Persistence/DatabaseMigrationRunner.cs and Api/Extensions/MigrationApplicationBuilderExtensions.cs. Adapted its master-first, then active tenants, before-request sequence. This project retains database-per-tenant SQL Server 2014 routing rather than schema/provider substitution. No platform-tenant/super-admin bootstrap, database creation, account seeds or business imports are copied.

## Startup

`await app.ApplyDevelopmentMigrationsAsync()` runs immediately after the API is built, before middleware/listening. Both `IsDevelopment()` and `DevelopmentMigrations:Enabled=true` are required. The flag is enabled in appsettings.Development.json. Production, Staging and Testing never run it even if that flag is supplied; existing documentation test hosts explicitly disable it.

1. Open the dedicated configured master and apply/verify its embedded numbered scripts.
2. Read active tenant registrations from that master.
3. Resolve each tenant in a new DI scope; verify the configured and actual SQL server/database identity using the existing connection factory.
4. Apply/verify that tenant's scripts before accepting any requests. A failure stops startup; no silent fallback or partially ready HTTP listener.

Schemas/scripts are packaged as embedded raw bytes, so startup works from a temporary build or published API without depending on the shell's current directory. The embedded SHA256 hashes match the existing deployed file journals; applied SQL files were not edited. Rebuild when adding a new numbered script.

Each database uses its existing independent journal and the same session application-lock resource as the operator CLI. Master uses platform.SchemaJournal. Tenant databases retain app.SchemaJournal or the older isolated dbo.SchemaJournal, with the matching original foundation hash/name. Both journals together are ambiguous and rejected. Applied checksum changes stop startup. Per-script transactions commit SQL and checkpoint together; replay verifies without changing timestamps. Concurrent starts serialize on each database lock.

An existing database with no app schema can receive the already approved additive web foundation and upgrades. Existing canonical dbo business tables remain untouched. A populated app schema without a journal is rejected rather than silently adopted. An empty registered Test target therefore receives its web foundation, but no users or business records. Database files are never created by the startup runner.

## Usage

Normal Development startup now handles the missing RoleName upgrade automatically:

```powershell
dotnet run --project src/CristoreServicesManagement.Api --launch-profile https
```

No separate SSMS role script or per-run confirmation is needed in Development. Existing accounts default to user; permissions and credentials are preserved. Admin promotion remains a separate explicit audited action.

Development's configured Windows identity needs the DDL rights to run approved migrations. Production keeps a least-privilege runtime identity and uses an explicitly invoked deployment tool. The Worker never runs migrations. Set `DevelopmentMigrations__Enabled=false` to deliberately suppress the Development migrator; missing upgrades will then need operator application before login can work.

## Verification

Focused isolated SQL Server 2014 tests cover environment gating, master/tenant initialization before login, raw resource bytes, no account seeds, repeat/concurrent startup, checksum drift and failed-upgrade rollback/checkpoint behavior. Existing backend regression tests must remain green. See PROGRESS.md for current results and actual Development application state; owner UI acceptance remains pending.

Measured result: 56 backend tests passed, no failures/skips; solution build had zero warnings/errors. The configured Development API was then started and applied pending upgrades to the local master, universal and Test. Direct and proxied HTTPS readiness returned 200. RoleName is present in both tenants. No accounts were seeded/promoted; Test has zero web users. The API is already running (details in PROGRESS.md); no second startup is needed to retry login.
