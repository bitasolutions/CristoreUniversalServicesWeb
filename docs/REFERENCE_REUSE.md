# Read-only code and rule references

Reviewed on 18 December 2026 for the owner's instruction to reuse existing code and salon frontend patterns. These references are source material, not authority to override current project requirements. No reference files were modified.

## Desktop implementation: primary business source

`D:\project\ServicesProjects\sqlserver\UniversalServices`

For every module, trace the actual form/designer/event handlers through validation, service/repository/model, SQL and database procedures. Record exact reusable files/methods and their database contracts in the module note. This source determines existing business behavior; a modernization proposal does not replace that investigation. Do not execute desktop startup or edit the reference repository.

## Additional desktop reference: UniversalServices-lic

`D:\project\ServicesProjects\sqlserver\UniversalServices-lic`

Added at the owner's request. Initial read-only inventory found UniversalServices.sln/UniversalServices.csproj and the Frm, Models, Services, Security and Upgrade folders. No root AGENTS.md, CLAUDE.md or README.md was found in that inventory. This is an additional desktop source reference; it does not automatically replace the primary UniversalServices baseline.

For the active module, compare the corresponding forms, event handlers, models, repositories/services, security behavior and upgrade code across both desktop references. Record the exact source version/files reused, meaningful differences and the reason for choosing a variant. Do not combine conflicting business rules silently, assume this variant is newer/correct in every area, or infer approved licensing requirements from the `-lic` folder name. Inspect actual code before making such claims.

Keep this repository read-only. Do not execute its application/startup/upgrades, alter its files or Git state, or apply its SQL to any database as part of referencing it. Existing modernization/security/migration/manual-acceptance rules remain in force. This documentation update has not ported or validated any module from this additional reference.

## Salon frontend and applicable guidance

Reference root: `D:\project\SpaSalon\CristoreSalonSpa`.

Reviewed guidance:

- `AGENTS.md` and `CLAUDE.md`: shared rules for agents; inspect before editing, preserve existing code/contracts, scope phases, numbered migrations, owner manual testing, no automated suites, build/type-check and document each change.
- `docs/ANGULAR_FRONTEND_IMPLEMENTATION_RULES.md`: typed service-only API calls, reactive forms, validation/errors, guards/interceptors, compact bounded workspaces, sticky internally scrolling tables, shared 15-row records/progress/More pager and owner manual handoff.
- `docs/CODEX_HANDOFF.md`: historical/current checkpoint style, preserving in-flight work and reporting prepared/unapplied migrations and owner acceptance honestly. Its salon feature work and prior approvals are not this application's scope or authorization.

Applicable conventions are incorporated into AGENTS.md, MODERNIZATION_RULES.md and UI_RULES.md so future agents do not need to copy the entire salon project or inherit its unrelated instructions.

## Candidate files to inspect and adapt when their module is active

All paths below are relative to the salon `frontend` directory. They exist in the reviewed reference; they are not copied implementation in UniversalServicesV3.

| Reference | Reuse opportunity | Required adaptation/check |
|---|---|---|
| src/app/shared/records-pager.component.ts | Loaded/total/progress/More toolbar | Keep actual/indeterminate totals; use Cristore endpoint contracts and style |
| src/app/shared/viewport-panel.directive.ts | Size a panel to remaining viewport | Fit this shell, avoid nested height subtraction and body-scroll fallback |
| src/app/shared/confirm-dialog.component.ts | Centered question/confirmation card, explicit outputs | Remove outside/backdrop cancellation; do not retain global destructive Enter confirmation |
| src/app/core/services/modal-scroll-lock.service.ts | Reference-counted nested modal scroll lock | Fit app naming and bounded shell; do not hide inaccessible content |
| src/app/shared/pos-notifications.component.ts | Shared message/notification presentation | Business-agnostic component; no POS/salon behavior or invented message contract |
| src/app/shared/product-edit-dialog.component.ts/html | Modal form layout and save/cancel behavior | Reuse layout/plumbing only, not product fields or persistence |
| src/app/core/guards/permission.guard.ts | Permission-based route access | Add trusted Admin full-access behavior consistently with API; retain tenant boundaries |
| src/app/core/services/auth.service.ts | Auth error/session/API flow organization | Its permission-array check alone does not establish this project's Admin bypass; do not copy browser token storage |
| src/app/features/settings/role-rules.ts | Role normalization/privilege administration patterns | Do not import salon permission names/role levels wholesale; implement agreed tenant Admin policy |
| src/app/core/services/tenant-context.service.ts | Tenant selection UI state | Browser-local tenant code is untrusted; server registry/session resolves the database |
| src/app/layout/app-shell.component.ts/html | Menu/user/tenant context composition | This reference includes a sidebar: replace with owner-required top menu and module cards |

Before adopting a component, inspect its dependencies, services, styles, inputs/outputs and backend contract. Extract the smallest reusable piece, adapt it in this workspace and note the source. Do not overwrite or refactor the salon project.

## Conflicts that must not be copied

- Sidebar navigation: owner explicitly requires none.
- Confirmation backdrop button currently emits cancellation: owner explicitly requires non-dismissible outside clicks.
- Auth service stores tokens in localStorage: retain this application's secure server-validated cookie/CSRF approach unless the owner approves a reviewed alternative.
- Permission-array-only checks: Admin must have full tenant access without individual grants, enforced centrally server-side and mirrored client-side.
- Salon PostgreSQL/MySQL migrations and specific business modules: this project targets SQL Server 2014 and the existing UniversalServices workflows.
- Salon deployment/build paths and feature checkpoint approvals: do not run those commands or carry their authorization into this project. Use appropriate temporary build output for this workspace and preserve running services.
- Earlier source recommendations to scaffold/rebuild or run tests: the current owner directs porting and manual testing only.

## Persisted owner visual references

The supplied table and navigation images were copied unchanged into `docs/ui-reference/table.png` and `docs/ui-reference/navigation.png`. The supplied inline confirmation image is described in UI_RULES.md; no local path was supplied for that third image. The source images' sample text and identities are illustrative, not application data.

## Development migrator source adaptation

Inspected src/SalonSpa.Infrastructure/Persistence/DatabaseMigrationRunner.cs and src/SalonSpa.Api/Extensions/MigrationApplicationBuilderExtensions.cs. Adapted master-first/active-tenant startup application into Infrastructure.SqlServer/Migrations and Api/Tenancy/DevelopmentMigrationExtensions.cs. Retained this project's SQL Server 2014 database-per-tenant factory, checksummed journals, locks and transactional checkpoints; embedded SQL preserves bytes. Did not copy schema/provider substitution, database-server creation, platform tenant bootstrap, account seeds or super-admin logic. Enabled automatically only for Development under the owner's newer instruction. Details: modules/development-migrator.md.
