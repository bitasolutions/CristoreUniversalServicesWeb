# Tenant provisioning Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Peter (the superadmin seeded in every tenant) can create a new company from **Platform › Companies**. One action creates its database from a script, applies all web migrations, registers it and enables it, with no restart and no config edit.

**Architecture:**
- A desktop baseline script (`database/baseline/000_desktop_schema.sql`) is embedded as its own migration group, `Baseline`. Only the provisioner runs it, and it is journaled in `app.SchemaJournal`; existing tenants never see it.
- `SqlTenantProvisioner` uses a server-level `Provisioning` connection to:
  1. insert the registry row as disabled;
  2. run `CREATE DATABASE`;
  3. apply the baseline and then the normal tenant migrations through `SqlDatabaseMigrator`;
  4. add the starting rows;
  5. enable the row.
- New tenants connect through a `TenantTemplate` connection string, with the registered database name substituted.

**Tech Stack:** .NET 10 minimal API, Dapper, SQL Server 2014 (12.0), xUnit internal SQL tests, Angular 22 (zoneless signals), Tailwind 4, Syncfusion menu.

**Spec:** `docs/superpowers/specs/2026-12-27-tenant-provisioning-design.md`

## Global Constraints

- SQL Server 2014 syntax only: no `CREATE OR ALTER`, no `DROP IF EXISTS`, no `STRING_AGG`.
- New databases: `COLLATE SQL_Latin1_General_CP1_CI_AS`, compatibility level 120.
- Applied scripts `database/universal/001–028` and master `0001–0002` are never edited.
- No master DDL; `platform.Tenants` is used as it is.
- Nothing is ever dropped by app code. A failed setup leaves the row disabled, and Retry setup is safe to repeat.
- Only the protected administrator (`app.Users.IsProtectedAdministrator=1`) with no password change pending may use `/api/platform/*`. Everyone else gets **404**, including tenant Admins.
- No real company names or data in the baseline, the snapshot, the tests or the samples.
- Exact copy:
  - "Creating companies is not available on this server."
  - Progress steps: "Creating database…", "Building tables…", "Applying updates…", "Finishing…".
- Test-created tenant databases use the fixture prefix with suffix `_P1`…`_P9`. The cleanup pattern is extended to `^CristoreServicesManagement_Internal_[a-f0-9]{12}_(Master|A|B|P[1-9])$`. The spec approved this ("Test-created tenant databases also use that prefix").
- Times shown in EAT. UI rules: modal forms, no outside-click dismissal, no page scroll.

## Review Focus

1. **A database name that already exists on the server but not in the registry** (for example `KijaniWaste`). It must be refused with 409 before anything is created or registered. The test is in Task 4.
2. **Two creates for the same code at the same moment.** Exactly one succeeds; the other gets 409 and no second database. The test is in Task 4.
3. **A tenant Admin, or peter with a password change pending, calling `/api/platform/tenants`.** Expect 404 and 403 respectively (403 comes from the existing pending-password middleware). The test is in Task 3.
4. **Upper-case or space-padded input** (code `" NewCo "`, database name `"new co"`). The code is trimmed and lower-cased. A database name containing a space is refused with 400, naming the field. The test is in Task 4.
5. **Retry on a row whose database already got some tables before the failure.** Retry finishes without errors, and the journal holds every script exactly once. The test is in Task 4.

---

### Task 1: Desktop baseline script and schema check

**Files:**
- Create: `database/baseline/000_desktop_schema.sql`
- Create: `database/baseline/expected-dbo-schema.txt` (signature snapshot, no data)
- Create: `database/baseline/README.md` (how both were generated, plus the accepted-differences list)
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/CristoreServicesManagement.Infrastructure.SqlServer.csproj` (embed `../../database/baseline/*.sql` as `Migrations.Baseline.%(Filename)%(Extension)`)
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/Migrations/SqlMigration.cs` (allow scope `"Baseline"`)
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/Migrations/SqlDatabaseMigrator.cs`
- Modify: `tests/CristoreServicesManagement.Tests/IsolatedTenantDatabases.cs` and `scratchpad/drop-internal.sql` (extend the name pattern to `P[1-9]`)
- Test: `tests/CristoreServicesManagement.Tests/BaselineSchemaTests.cs`

**Interfaces:**
- Produces:
  - `SqlMigration.Embedded("Baseline")`, which returns exactly one item, `000_desktop_schema.sql`.
  - `Task SqlDatabaseMigrator.ApplyBaselineAsync(SqlConnection connection, Action<string>? report = null, CancellationToken ct = default)`. It:
    - refuses a database that already has any `dbo` user table and no `000_desktop_schema.sql` journal row, with "Refusing to build tables in a database that already has business tables.";
    - otherwise applies the baseline in one transaction with the same lock, batch split and journal (`app.SchemaJournal`, creating `app` schema and journal if missing);
    - is a verified no-op when already journaled.
  - `internal static class SchemaSignature { static Task<string> ReadAsync(SqlConnection db) }` in the test project. It returns sorted lines covering:
    - tables;
    - columns (name, type, length/precision/scale, nullability, identity, default definition);
    - primary keys, unique indexes, foreign keys and check constraints;
    - procedure and view names.
  - Constraint names are excluded, because the desktop uses auto-numbered names.

- [ ] **Step 1: Generate the snapshot.** Run a one-off `sqlcmd` script (kept in scratchpad; the README records it) against **KijaniWaste, SELECT on catalog views only**. It writes the `SchemaSignature` format to `expected-dbo-schema.txt`.
  - Objects that migrations 001–028 create are removed. Detect them by applying 001–028 on top of `evidence/legacy/schema.sql` in an isolated DB and diffing against the legacy-only signature.
  - Columns that 001–028 add to desktop tables are removed in the same way.
  - Expected: the file exists, is under 2,000 lines and has no row data.
- [ ] **Step 2: Write the failing tests** in `BaselineSchemaTests` (`[Collection("Internal tenant SQL")]`, `[InternalSqlFact]`). Each uses a fresh `<prefix>_P1` database created and dropped within the test:

```csharp
// BaselineMatchesTheDesktopSchema
await migrator.ApplyBaselineAsync(db);
Assert.Equal(File.ReadAllText(Path.Combine(IsolatedTenantDatabases.Root, "database/baseline/expected-dbo-schema.txt")).ReplaceLineEndings("\n").Trim(),
             (await SchemaSignature.ReadAsync(db)).Trim());

// BaselineThenMigrationsGiveAWorkingTenant
await migrator.ApplyBaselineAsync(db); await migrator.ApplyTenantAsync(db);
Assert.Equal(29, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.SchemaJournal"));   // 000 + 001..028
Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.Users WHERE IsProtectedAdministrator=1"));

// BaselineRunsOnceAndRefusesExistingBusinessDatabases
await migrator.ApplyBaselineAsync(db); await migrator.ApplyBaselineAsync(db);   // second is "Verified"
await Assert.ThrowsAsync<InvalidOperationException>(() => migrator.ApplyBaselineAsync(tenantA)); // fixture TenantA has dbo tables
```

- [ ] **Step 3: Run them to verify they fail.** Run `bash $S/t.sh "FullyQualifiedName~BaselineSchemaTests"`. Expected: FAIL (unknown scope "Baseline" / missing method).
- [ ] **Step 4: Write `000_desktop_schema.sql`.**
  - Start from `evidence/legacy/schema.sql` (51 tables, 7 procedures), then add the desktop-only objects that KijaniWaste has beyond it, as the Step 1 diff shows (for example `tblReceipt`, `mpesa_details_deleted`, the `Update001/002` columns, the 3 views and the extra procedures).
  - Each table or index is wrapped in `IF OBJECT_ID(N'dbo.x',N'U') IS NULL`, and each procedure or view is created via `EXEC(N'…')` behind an `OBJECT_ID` guard.
  - No `INSERT`s. No `ON [PRIMARY]` or WITH-option noise is needed.
- [ ] **Step 5: Implement** the scope, the embedding and `ApplyBaselineAsync`, then extend the cleanup pattern.
- [ ] **Step 6: Run the tests to verify they pass.** Same command. Expected: 3 passed, `leftover=0`. Every difference from the snapshot is either fixed in the script or listed with its reason in the README.
- [ ] **Step 7: Commit.** `git commit -m "feat(platform): desktop baseline schema script and check"`

### Task 2: Template connection for new tenants

**Files:**
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/Tenancy/TenantConnectionSettings.cs`
- Test: `tests/CristoreServicesManagement.Tests/TenantRoutingTests.cs`

**Interfaces:**
- Produces:
  - `public const string TemplateConnectionName = "TenantTemplate";`.
  - `ForTenant` reads `ConnectionStrings:TenantTemplate` when `tenant.ConnectionName == TemplateConnectionName` and sets `InitialCatalog = tenant.DatabaseName`.
  - The template itself must have no `Initial Catalog` (or the value `master`); otherwise it throws `ConfigurationInvalid`.
  - All existing checks still apply, including `IsBusinessDatabaseName` and the master-name refusal.

- [ ] **Step 1: Write the failing tests:**

```csharp
// TemplateConnectionUsesTheRegisteredDatabase
var s = new TenantConnectionSettings(n => n switch { "Master" => "Server=.;Database=Reg;Integrated Security=true", "TenantTemplate" => "Server=.;Integrated Security=true", _ => null });
Assert.Equal("NewCo_Db", s.ForTenant(Reg("TenantTemplate", "NewCo_Db")).InitialCatalog);
// TemplateConnectionRefusesTheMasterDatabaseAndATemplateWithADatabase
Assert.Throws<TenantRoutingException>(() => s.ForTenant(Reg("TenantTemplate", "Reg")));
Assert.Throws<TenantRoutingException>(() => WithTemplate("Server=.;Database=X;Integrated Security=true").ForTenant(Reg("TenantTemplate", "NewCo_Db")));
```

- [ ] **Step 2: Run** `t.sh "FullyQualifiedName~TenantRoutingTests"`. Expected: FAIL.
- [ ] **Step 3: Implement** in `TenantConnectionSettings.ForTenant`.
- [ ] **Step 4: Run** the same command. Expected: all TenantRoutingTests pass.
- [ ] **Step 5: Commit.** `feat(platform): template connection for provisioned tenants`

### Task 3: Superadmin on the session and the platform policy

**Files:**
- Modify: `src/CristoreServicesManagement.Contracts/Models.cs` (`SessionView` gains trailing `bool Superadmin = false`)
- Modify: `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlApplicationStore.cs` (`GetSession` and the login session: `Superadmin = IsProtectedAdministrator && !MustChangePassword`)
- Modify: `src/CristoreServicesManagement.Api/Tenancy/TenantSession.cs` (claim `"superadmin"="true"`; `public static bool IsSuperadmin(ClaimsPrincipal)`); `/api/auth/me` includes it
- Create: `src/CristoreServicesManagement.Api/Platform/PlatformEndpoints.cs` (`MapPlatform(this WebApplication app)`; group `/api/platform`, filter returning `Results.NotFound()` unless `IsSuperadmin`)
- Test: `tests/CristoreServicesManagement.Tests/PlatformAccessTests.cs`

**Interfaces:**
- Produces:
  - `SessionView.Superadmin`.
  - `TenantSession.IsSuperadmin(ClaimsPrincipal user)`.
  - The route group `app.MapGroup("/api/platform").RequireAuthorization().AddEndpointFilter(SuperadminOnly)`, which Task 4 adds endpoints to.
  - `GET /api/platform/tenants` stays a stub returning `[]` until Task 4.

- [ ] **Step 1: Write the failing tests.** They use the existing protected-administrator test helpers in `ProtectedAdministratorTests`, which set peter's password in the isolated DB.
  - `OnlyPeterReachesThePlatform`:
    - peter, signed in after changing his password: `GET /api/platform/tenants` gives 200 and `/api/auth/me` has `Superadmin == true`;
    - a seeded `admin`: 404 and `Superadmin == false`;
    - an ordinary user: 404.
  - `PeterWithAPendingPasswordChangeIsNotSuperadmin`: 403 (existing middleware) and `Superadmin == false`.
- [ ] **Step 2: Run** `t.sh "FullyQualifiedName~PlatformAccessTests"`. Expected: FAIL (404 for peter / property missing).
- [ ] **Step 3: Implement** as in Interfaces.
- [ ] **Step 4: Run** the same command, plus `TenantAuthenticationTests` and `ProtectedAdministratorTests`. Expected: all pass.
- [ ] **Step 5: Commit.** `feat(platform): superadmin session flag and platform route group`

### Task 4: Provisioner and endpoints

**Files:**
- Create: `src/CristoreServicesManagement.Contracts/Platform.cs`
- Create: `src/CristoreServicesManagement.Application/Platform/ITenantProvisioner.cs`
- Create: `src/CristoreServicesManagement.Infrastructure.SqlServer/Platform/SqlTenantProvisioner.cs`
- Modify: `src/CristoreServicesManagement.Api/Platform/PlatformEndpoints.cs` and `Program.cs` (register the provisioner as scoped; `app.MapPlatform()`)
- Modify: `src/CristoreServicesManagement.Api/appsettings.Development.json`. **Local only, never committed.** Add `TenantTemplate` and `Provisioning`, copying the server and auth from TenantOne, with no database (Provisioning uses `Initial Catalog=master`). Document the keys in `docs/configuration/tenant-routing.example.json` (committed, with empty values).
- Modify: `tests/.../TenantApiHost` config (supply both keys from the fixture admin connection)
- Test: `tests/CristoreServicesManagement.Tests/TenantProvisioningTests.cs`

**Interfaces:**
- Produces (Contracts):

```csharp
public sealed record PlatformTenantView(Guid Id, string Code, string Name, string DatabaseName, bool Ready, DateTime CreatedUtc);
public sealed record CreateTenantInput(string Code, string Name, string? DatabaseName);
public sealed record ProvisionResult(PlatformTenantView Tenant, IReadOnlyList<string> Steps, string? FailedStep, string? Error);
```

- `ITenantProvisioner`:
  - `Task<bool> AvailableAsync()`;
  - `Task<IReadOnlyList<PlatformTenantView>> ListAsync(CancellationToken)`;
  - `Task<ProvisionResult> CreateAsync(CreateTenantInput, CancellationToken)`;
  - `Task<ProvisionResult> RetryAsync(Guid id, CancellationToken)`.
- Endpoints:
  - `GET /api/platform/tenants` returns 200 with a list; the response sets header `X-Provisioning: off` when unavailable.
  - `POST /api/platform/tenants` returns:
    - 200 with `ProvisionResult` (also when a step failed, with `FailedStep` set);
    - 400 on bad input, as a problem with `title` naming the field;
    - 409 for a taken code or database;
    - 503 with "Creating companies is not available on this server." when unconfigured.
  - `POST /api/platform/tenants/{id}/retry` returns 200 `ProvisionResult` or 404.
- Rules the provisioner enforces:
  - **Code:** trimmed and lower-cased; `^[a-z0-9][a-z0-9_-]{0,49}$`.
  - **Name:** trimmed, 1–150 characters.
  - **DatabaseName:** defaults to `Cristore_` + the code with `-` replaced by `_`; must match `^[A-Za-z][A-Za-z0-9_]{0,99}$`, pass `IsBusinessDatabaseName`, and not equal the master catalog.
  - **Taken:** the code or database name is already in `platform.Tenants`, or `DB_ID(@name)` is not null on the server.
- **Lock:** `sp_getapplock 'cristore-tenant-provisioning'`, Exclusive, owner Session, timeout 30000. On timeout it throws `ConcurrencyConflictException("Another company is being created; try again.")`, which maps to 409.
- Steps, each reported to `Steps` with the exact copy:
  1. Insert the row (`Enabled=0`, `ConnectionName='TenantTemplate'`, `DatabaseServerName=SERVERPROPERTY('ServerName')`).
  2. "Creating database…": `CREATE DATABASE [x] COLLATE SQL_Latin1_General_CP1_CI_AS` if `DB_ID` is null, then `ALTER DATABASE … SET COMPATIBILITY_LEVEL = 120`. The name is quoted with `QUOTENAME` after validation.
  3. "Building tables…": `ApplyBaselineAsync`.
  4. "Applying updates…": `ApplyTenantAsync`.
  5. "Finishing…":
     - insert `company_details(idcompany=1, name, email='', image=0x)` if no row exists;
     - insert `system_code(idsystem_code=1)` if missing;
     - set `Enabled=1`.
- Step 1 is skipped on retry. A step exception yields `FailedStep` and a plain `Error`, and the row stays disabled.

- [ ] **Step 1: Write the failing tests.** Database names are `<fixture prefix>_P1…P5`; each test drops its own databases in `finally` through `InternalDatabases`.
  - `CreatingACompanyBuildsAReadyTenant`:
    - result `Ready == true`, `Steps` equals the four progress strings, `FailedStep` is null;
    - the registry row is `Enabled=1` with `ConnectionName='TenantTemplate'`;
    - the new DB's journal count is 29;
    - `company_details.name` equals the input name;
    - `POST /api/auth/login` with the new code and a wrong password returns 401, not 400 (the tenant resolves).
  - `TakenNamesAreRefused`: database `KijaniWaste`-style collisions, using the fixture's `TenantA` catalog name, give 409 with no new registry row. A duplicate code also gives 409.
  - `InputIsCleanedOrRefused`: `" NewCo "` gives code `newco`; database `"new co"` gives 400 with a title containing "Database name".
  - `RetryFinishesAPartlyBuiltCompany`:
    - set up: insert a disabled row by hand, create its database and apply only the baseline;
    - `RetryAsync` gives `Ready == true` and a journal of 29, with every script exactly once.
  - `TwoCreatesForOneCodeMakeOneCompany`: `Task.WhenAll` of two POSTs gives one 200 and one 409, and only one database exists.
  - `UnconfiguredServerRefusesCreation`: a host without `Provisioning` gives 503 with the exact copy.
- [ ] **Step 2: Run** `t.sh "FullyQualifiedName~TenantProvisioningTests"`. Expected: FAIL (endpoint stub / types missing).
- [ ] **Step 3: Implement** the contracts, the provisioner and the endpoints. Provisioning commands use `commandTimeout: 300`.
- [ ] **Step 4: Run** the same command. Expected: 6 passed, `leftover=0`.
- [ ] **Step 5: Commit**, leaving appsettings.Development.json out. `feat(platform): create companies from a script`

### Task 5: Platform › Companies screen

**Files:**
- Modify: `frontend/src/app/api.ts`
  - `Session` gains `superadmin: boolean`.
  - Add the `PlatformTenant`, `CreateTenantInput` and `ProvisionResult` interfaces, mirroring the contracts in camelCase.
- Create: `frontend/src/app/features/platform/platform.service.ts`, with `list()`, `create(input)` and `retry(id)`.
- Create: `frontend/src/app/features/platform/companies.component.ts`
- Create: `frontend/src/app/features/platform/create-company-dialog.component.ts`
- Modify: `frontend/src/app/app.routes.ts`. Add route `platform/companies` with `canActivate: [sessionGuard, superadminGuard]`; `superadminGuard` lives in `core/` beside `adminGuard` and redirects to `''`.
- Modify: `frontend/src/app/app.ts` (menu). Add a **Platform** top item with a **Companies** child, only when `session.superadmin`.

**Interfaces:**
- Consumes the Task 4 endpoints and Task 3's `superadmin`.

- [ ] **Step 1: Write the browser QA script** `scratchpad/qa-platform.mjs` (API stubbed with `page.route`, like `qa-receipts.mjs`). It asserts:
  - the Platform menu appears only when `superadmin: true`;
  - the table shows Code / Name / Database / Status ("Ready" / "Setup failed") / Created (EAT, `dd MMM yyyy HH:mm`);
  - the Create company dialog:
    - Database name auto-fills `Cristore_<code>` until it is edited by hand;
    - Create is disabled while running, and the four progress lines appear in order;
    - on success it shows "Created <name>. Sign in with company code <code> as peter.";
    - on failure it shows "Setup failed at <step>: <error>" and a **Retry setup** button;
    - backdrop clicks don't close it;
  - a 503 shows the exact copy and disables Create;
  - `docFits` at 1280 and 910 (no document scroll).
- [ ] **Step 2: Run it** (`ng build --configuration development`, serve on 4399, `QA=qa-platform.mjs node run-qa2.cjs`). Expected: FAIL (route missing).
- [ ] **Step 3: Implement.** The progress lines come from the returned `Steps`, shown one by one as the request runs: a spinner on the current step label, ticks for returned steps. The design leaves the polling choice to the builder; a single request is chosen, since creation takes a few seconds.
- [ ] **Step 4: Run** QA, `npx tsc --noEmit -p tsconfig.app.json` and the dev build. Expected: all checks pass with no build warnings. Look at the screenshots.
- [ ] **Step 5: Commit.** `feat(platform): companies screen for peter`

### Task 6: Handoff

**Files:**
- Create: `docs/modules/M30-tenant-provisioning-handoff.md`. It covers:
  - the owner test checklist;
  - the config keys to add;
  - the first real run against the local server;
  - the "Update all databases" follow-up;
  - the production identity note.
- Modify: `PROGRESS.md` (new Latest entry; rename the previous one to Previous)

- [ ] **Step 1:** Run the full backend suite (`t.sh ""`). Expected: everything passes (≈410), `leftover=0`.
- [ ] **Step 2:** Write the handoff and the PROGRESS entry with the actual results.
- [ ] **Step 3: Commit.** `docs: M30 tenant provisioning handoff`
