# Latest: M13 regular-customer billing and payments, ready for owner UI testing (19 December 2026)

- **Generate a year:** Customers › Billing. A preview with flags (credit carried, paid nothing, new customer, missing bills), then one confirmed Generate. Re-runs only fill gaps, and every run is logged per customer.
- **Payments:** regular-customer payments are written exactly as the desktop writes them, and recorded as income in the money accounts. Each payment shows "What was updated" (before → after). A reversal requires a reason and nothing is deleted. Accounts › Income lists all income.
- **Migration 014** only adds tables and permissions. It was applied in Development to tenant-a and tenant-b; KijaniWaste is untouched.
- **Tests:** backend 131/131 and the frontend build pass. Isolated test databases are now always dropped after the tests.
- **Handoff and checklist:** docs/modules/M13-regular-billing-handoff.md.

# Latest: M07 roles with default permissions, and users — ready for owner UI testing (19 December 2026)

- **Owner decisions:** scope is roles **and** users; live role permissions (role defaults + individual extras); Admin fixed with full access; the built-in User role defaults to every permission except Manage users.
- **Users and roles screen** (menu Users, Home card, `users.manage`):
  - Users tab: create with a temporary password (Generate; change required at first sign-in), edit role / enabled / extra permissions, reset password (unlocks, signs out). Your own account and the protected administrator can't be changed.
  - Roles tab: name and grouped permission checkboxes; create, edit and delete (unused custom roles only) are **Admin only**.
  - A non-Admin manager can only give roles and extras within their own permissions and can't change Admins.
- **Migration:** tenant migration 011 (Roles Id and unique name; role CHECK widened to any role in app.Roles; new app.RolePermissions seeded for User; built-in role trigger; app.ResetUserPassword procedure; least-privilege grants). SQL Server 2014 compatible.
- **Frontend fix:** sessions with a custom role were rejected as invalid; any role code is now accepted.
- **Docs:** handoff and checklist in docs/modules/M07-roles-users-handoff.md.
- **Verification:** backend 89/89 passed (2 new; existing "no permission" tests moved to a synthetic no-permission role, and the runtime-grant test now checks that passwords, stamps, usernames and peter stay unwritable); Angular production build passed. Development API restarted; 011 applied to tenant-a and tenant-b; `/api/roles` answers 401 when signed out. Nothing checked in a browser.
- **M11 accounts (expenses, payables, receivables, suppliers, types, services):** implemented, migration 012 applied in Development, 94/94 tests pass. Handoff: docs/modules/M11-expenses-payables-handoff.md.
- **M12 invoices, payments received and money accounts:** credit-customer invoices with PDF, payments by Cash / M-Pesa / Bank transfer applied to invoices, reversals, money accounts (Petty cash and Mobile money seeded, bank accounts added by users) shared with expense payments, receivables now invoice balances only. Migration 013 applied in Development, 115/115 tests pass, frontend build clean. Awaiting owner UI testing. Handoff: docs/modules/M12-invoices-receipts-accounts-handoff.md.
- **Next:** owner UI checks of M02.1–M10 and M07; commit when asked.

# M09 M-Pesa payments and raw messages — ready for owner UI testing (19 December 2026)

- **M09:** an M-Pesa menu item, Home card and screen with two tabs, porting desktop ProcessedMpesa and MpesaFullMessages.
- **Payments tab:**
  - date range (today by default), search, Unmatched only, server paging and the filter's total amount;
  - Excel (.xlsx, own writer, at most 50,000 rows);
  - delete, for **unmatched payments only** (owner decision): a required reason, moved to mpesa_details_deleted in one audited transaction.
- **Raw messages tab:** search by day and/or text.
- **Migration:** tenant migration 010 (runtime grants: payments SELECT/DELETE, deleted SELECT/INSERT, messages SELECT).
- **Docs:** handoff and checklist in docs/modules/M09-mpesa-handoff.md.
- **Verification:** backend 87/87 passed (4 new); Angular production build passed.
- **Next:** M07 roles with default permissions.

# M08 message templates, builder and test SMS/WhatsApp — ready for owner UI testing (19 December 2026)

- **M08:** a Messages menu item, Home card and Message templates screen (list with search and paging, icon edit), porting desktop SmsTemplate to dbo.TblSms.
- **Builder:**
  - placeholder toggles that insert at the cursor or remove;
  - a 160-character remaining counter;
  - a preview with example values that warns when the filled message is longer than one SMS.
- **Rules:**
  - Titles are upper-cased and unique for new templates and renames (the receipt flow finds PAYMENT RECEIPT by title).
  - Placeholder columns are derived from the text.
  - Stale 409, audit, no delete.
- **Migration:** tenant migration 009 (runtime grants only).
- **Test sends:** Test SMS (a live send of the desktop test text through the tenant's SMS API; key decrypted on the server only; 5 a minute; audited; needs the SMS cipher settings) and Test WhatsApp (opens WhatsApp Web) on the Settings SMS card, for `messages.send`.
- **Docs:** handoff and checklist in docs/modules/M08-message-templates-handoff.md.
- **Verification:** backend 83/83 passed (5 new; the SMS gateway is stubbed in tests); Angular production build passed.
- **Next:** M09 M-Pesa displays, then M07 roles.

# M10 M-Pesa API settings + SMS modem fields hidden — ready for owner UI testing (19 December 2026)

- **SMS:** the modem fields (COM port, baud, GSM timeout) are hidden from the SMS card and dialog by owner request; the stored values are kept and sent back unchanged for the desktop.
- **M10:** a fourth Settings card, M-Pesa API, porting desktop MpesaApiSettings to dbo.tblMpesaApiAuth.
  - Desktop required-field order.
  - Write-only key, secret and initiator password.
  - Stale 409; audit without secrets; Uploaded 0 on create and 1 on update.
  - The desktop's broken external password push is not ported.
- **Migration:** tenant migration 008 (runtime grants only).
- **Docs:** handoff and checklist in docs/modules/M10-mpesa-api-settings-handoff.md.
- **Verification:** backend 78/78 passed on isolated databases (1 new test plus the 403 and no-DELETE checks); Angular production build passed.
- **Next:** M08 message templates and builder (with test send), M09 M-Pesa displays, M07 roles.

# Owner UI rules and customers update (M04.1) — ready for owner UI testing (19 December 2026)

- **UI rules (all modules, recorded in docs/UI_RULES.md):** icon row actions; `-` in empty cells; X at the top right of every modal; Save and add another on the bottom left; Save, then a red Cancel.
- **Customers:** estate filter, then house no.; Active by default; sorted by estate, house no., house code; Account column hidden; Account date shown; new account dates limited to the current year (not future); tel numbers already used by anyone (tel or second tel) refused, checked as you leave the field and again on save. No migration. Details and checklist: docs/modules/M04-customers-handoff.md (M04.1).
- **Verification:** backend 77/77 passed on isolated databases (3 new customer tests); Angular production build passed with no warnings. Not yet checked in a browser; the running API still has the old build.

# M06 tenant settings — implemented, ready for owner UI testing (19 December 2026)

- **Owner redirect:** skip ahead to creation/update work: tenant details, roles with default permissions, message templates, M-Pesa displays, and the M-Pesa form. Batch plan and owner decisions: docs/modules/M06-M10-settings-roles-messaging-mpesa-plan.md (API settings form; write-only, desktop-compatible secrets; live role permissions; M-Pesa delete, test send and Excel included).
- **Implemented:** canonical company_details/tblsmssettings API with logo, write-only secrets (desktop-compatible SMS key cipher from server config only), version-token stale check, audit without secrets, and tenant migration 007 (batch permissions + grants; **not yet applied**). Angular Settings screen with three cards and modals.
- **Verification:** backend 74/74 passed (3 new); solution build 0 warnings/errors; Angular production build passed.
- **Next:** M10 M-Pesa API settings (same screen), then M08 templates (+ test send), M09 M-Pesa displays, and M07 roles.
- **Not yet done:** the restart that applies 006 + 007, the SMS cipher configuration (desktop values, server secrets only), and the owner manual checks (docs/modules/M06-tenant-settings-handoff.md).

# M05 opening balances — implemented, ready for owner UI testing (19 December 2026)

- **Trace:** desktop CustomerOpeningBalance and GeneralList (both sources identical) traced read-only and checked against live data. The desktop dialog had no year filter and contradictory statement handling, and it has never left a statement trace in universal.
- **Owner decisions:** selected year only; set the OB line amount (insert with IsOpeningAcc=1 if missing); reason required and audited; charges mode included. Interpretation (from the data): the OB line follows its own bill year, and the customer charge follows the latest year only (see the plan).
- **Implemented:** canonical dbo.balance API with year list, search/estate filters, opening and charges corrections in one transaction, stale-edit 409, audit with reason, the new opening-balances.write permission, and tenant migration 006 (widened permission CHECK + column-level statement amount grant; **not yet applied**). Angular screen and modals.
- **Verification:** backend 71/71 passed (5 new); solution build 0 warnings/errors; Angular production build passed.
- **Not yet done:** the API restart that applies 006 (API PID 43048 still runs the M04 build), and the owner manual checks (docs/modules/M05-opening-balances-handoff.md). Test in tenant-b; tenant-a holds real balances.

Plan: docs/modules/M05-opening-balances-plan.md. Handoff and checklist: docs/modules/M05-opening-balances-handoff.md. Uncommitted on feature/tenant-auth-ui-foundation. M04, M03, M02.1 and peter UI checks are also still pending.

# M04 customers — implemented, ready for owner UI testing (18 December 2026)

- **Trace:** customer module traced read-only (both desktop sources identical) and checked against live data. Desktop defects confirmed in data: 699 bare house codes from the edit bug, first-payment-month reset on edit, non-atomic create.
- **Parity question resolved:** missing 2024 zero OB lines are explained by the InvoicingService cleanup before IsOpeningAcc existed.
- **Owner decisions:** full create parity (OB line + Cash/Monthly balance row); opening balance read-only after create; estate change gives a new house number; Excel later.
- **Implemented:** canonical dbo.customer API with an atomic create, stale-edit 409, audit, tenant migration 005 (runtime grants, not yet applied), and the Angular customers list and wide modal.
- **Verification:** backend 66/66 passed; solution build 0 warnings/errors; Angular type-check and production build passed.
- **API restarted (owner-approved):** stopped PID 18492; new Development API PID 43048 (log .artifacts/dev-api/m04.stdout.log). Startup **applied 005 to tenant-a (universal) and tenant-b (Test)**; grants verified (no DELETE). Readiness 200 direct and via :4200; /api/customers 401 signed out. No customer data changed: both tenants still have 2,104 customers and next account 103349.
- **Not yet done:** owner manual checks (docs/modules/M04-customers-handoff.md). Test creates in tenant-b; tenant-a writes real financial rows.

Plan: docs/modules/M04-customers-plan.md. Handoff and checklist: docs/modules/M04-customers-handoff.md. Uncommitted on feature/tenant-auth-ui-foundation. M03, M02.1 and peter UI checks are also still pending.

# Protected tenant administrator (earlier, 18 December 2026; M04 at the top is the latest)

Owner requested one protected peter administrator per tenant and seeded Admin/User roles. Implemented additive tenant migration 003_protected_administrator.sql, self-only password API, first-login access gate, hidden account listing, and mandatory Angular password modal. Existing accounts/business data preserved; no role promotion of existing accounts. Future tenant initialization uses the same migration sequence. UI manual acceptance pending.

See docs/modules/protected-tenant-administrator.md for scope and manual steps.

Recorded 18 December 2026:

- Full backend suite on fresh isolated SQL Server 2014 databases: **57 passed, 0 failed, 0 skipped** (27 s), including the new ProtectedAdministratorTests end-to-end check (forced change, self-only change, hidden from other Admin, immutable role/flag/delete, replay keeps changed hash, tenant-b independent). Separate temporary artifacts; running API untouched.
- Full solution build: **0 warnings, 0 errors**. Frontend `npx ngc -p tsconfig.app.json --noEmit`: success.
- Development startup (API PID 28300, log .artifacts/dev-api/protected-admin.stdout.log) verified master 0001/0002 and tenants 001/002, and **applied 003_protected_administrator.sql to tenant-a (universal) and tenant-b (Test)**. No other accounts changed or promoted.
- Owner UI manual testing of M02.1 and the peter password flow: **not yet performed** (owner will test later; work continues meanwhile).
- Note: the initial peter password is shared across tenants and appears in test source; it is only usable until the mandatory first-login change. Change it in every tenant before any non-local exposure.

Known issue (deferred by owner): API logs show the SQL Server connection negotiating **TLS 1.0**. Investigate SQL Server 2014 TLS 1.2 support/client settings later; no change made.

# M03 estates — implemented, ready for owner UI testing (18 December 2026)

Owner chose to continue before M02.1 manual testing.

- **Trace:** the estate module in both desktop sources (identical) and the canonical dbo.estate schema were traced read-only.
- **Owner decisions:** Start No fully editable; filter on code or name; prototype estate endpoints replaced (app.Estates table kept); scope was backend, then UI.
- **Implemented:** the canonical dbo.estate API, validation with the desktop defects fixed, stale-edit 409, audit, tenant migration 004 (runtime grants, not yet applied anywhere), and the Angular estates list and modal.
- **Verification:** backend 61/61 passed; solution build 0 warnings/errors; Angular type-check and production build passed.
- **API restarted (owner-approved):** stopped old PID 28300; new Development API PID 18492 (log .artifacts/dev-api/m03.stdout.log). Startup verified 001–003 and **applied 004 to tenant-a (universal) and tenant-b (Test)**; both now grant app_runtime SELECT/INSERT/UPDATE on dbo.estate. Readiness 200 direct and via :4200; /api/estates 401 when signed out. No estate data changed.
- **Not yet done:** owner manual checks (docs/modules/M03-estates-handoff.md).

Plan: docs/modules/M03-estates-plan.md. Handoff and checklist: docs/modules/M03-estates-handoff.md. Uncommitted, on branch feature/tenant-auth-ui-foundation. M02.1 and peter UI checks are also still pending.

# Progress — where we are and what is next

Updated: 18 December 2026. Shared checkpoint for Codex and Claude Code. Read AGENTS.md, CLAUDE.md and docs/MODERNIZATION_RULES.md first.

## Where we are

**Current phase: M02.1 UI — tenant login and shared workspace shell implemented; ready for owner manual testing.**
**Next: owner checks M02.1 using docs/modules/M02.1-ui-handoff.md. Fix reported issues before the next UI/business part.**
**Owner acceptance: UI/business modules have not yet been manually accepted. Internal success is recorded separately.**

The owner's latest instruction authorizes internal backend tests and continuing verified backend parts. The owner resumes manual testing when UI work starts. This supersedes the earlier manual-only backend stop gates. No browser/UI suite, deployed migration or process restart was authorized merely for verification.

| Area | Current status | Next action |
|---|---|---|
| Source/rules | Primary WinForms plus UniversalServices-lic compared for login; selected primary files identical; read-only references preserved | Keep porting actual existing workflows and canonical tables |
| M01.1 registry/routing | 14 focused checks passed on isolated SQL Server 2014; reproduced original CHECK failure before correction | Keep fail-closed context and verified database routing |
| Local master | Read-only inspection found corrected Code_v2 CHECK enabled/trusted and tenant-a/universal, tenant-b/Test registered | Owner deployment/checksum state remains separate from metadata inspection |
| M01.2 login/session | Candidate tenantCode required; cookie binds tenant ID/code/version; active registration/user/stamp checked every request; no HTTP Application fallback | Final backend regression, then typed frontend integration |
| M01.3 Admin/grants | Trusted tenant role; Admin needs zero grants; role migration now applied in both local tenants | Existing universal account can be tested; Test has no web accounts |
| M02.1 UI | Reactive tenant login, typed session/API, top menu/module hub, shared dialogs and bounded viewport implemented | Ready for owner manual checks; list/business forms remain later parts |
| M03–M05 business ports | Existing app estate/customer/opening prototypes preserved, not canonical WinForms ports | Trace and port estates, then customers, then opening balances separately |
| Billing/payments/jobs | Not activated; Worker heartbeat only | Wait for accepted modules and understood financial/reconciliation rules |

## This session

- Updated shared rules to permit focused internal backend verification and progression to the UI handoff.
- Added isolated SQL fixtures and routing/authentication/authorization checks; existing useful regression checks now use fresh internal databases rather than the existing Test database.
- Initial routing run: 14 passed. Tenant routing/auth run: 19 passed.
- First complete backend run: 46 passed, 1 failed because the new runtime-role assertion expected object error 229 for a column denial (actual 230). Corrected the assertion; denial itself worked.
- Final complete backend suite: **48 passed, 0 failed, 0 skipped**, against actual local SQL Server 2014 (12.0.2000.8), 25 seconds test duration. Full solution build: **0 warnings, 0 errors**. Both used separate temporary artifacts.
- Internal fixtures use only newly created CristoreServicesManagement_Internal_<random> databases with synthetic rows and are retained for inspection. No deployed business data, reference repositories, running apps, financial records or jobs were changed.
- Applied baseline migration files remain unchanged. No commit/push or app restart performed.
- Retained fixture sets (each has Master/A/B): 93eb2877b037, 1409548ffeab, 19e04c833d3a, 8d8bcbeaea7b, 3aff10b0529a, 6f97789f8fa2. These 18 newly created databases contain synthetic evidence only; no automatic destructive cleanup was performed.

## Migrations and deployment

| File | Scope | State |
|---|---|---|
| master/0001_tenant_registry.sql | Master/control-plane | Existing owner-applied foundation, preserved byte-for-byte |
| master/0002_fix_tenant_code_validation.sql | Master/control-plane | Applied/verified and journaled by the newly authorized Development startup migrator |
| database/universal/001_web_foundation.sql and original isolated 001 | Existing tenant prototype/security baseline | Preserved; do not rerun one foundation over the other |
| database/universal/002_web_roles.sql | Each tenant's secure web identities | **Applied and journaled in universal and Test** by Development startup |

The role migration adds RoleName default user, a strict role CHECK and role-change audit trigger. No existing account is auto-promoted and no dbo.user passwords/IDs are changed. A new migrate-file operator mode journals one upgrade against the existing selected database, avoiding replay of its different foundation. Bootstrap for an empty identity table now creates Admin with no individual grants.

Development configuration uses Master/TenantOne/TenantTwo matching the owner's local registrations. HTTP no longer reads Application. Existing old cookies must reauthenticate. The new frontend sends tenantCode and expects the tenant-bound server session. The previous prototype is preserved without an active route. Development API startup now applies and verifies prerequisites automatically; Production deployment remains explicit.

## M02.1 UI session

- Owner requested continuation. Implemented the bounded tenant-login/shell/dialog plan in docs/modules/M02.1-ui-plan.md; handoff/manual checklist is docs/modules/M02.1-ui-handoff.md.
- New active client: HttpClient API and centralized safe errors/CSRF, in-memory AuthService, reactive company login, server-session restoration, mirrored Admin/grants, lazy Home route, dark horizontal navigation/account dropdown and honest module cards.
- Authenticated requests carry the server-confirmed company code so a different tenant cookie from another browser tab cannot silently redirect a stale screen's action. No browser-trusted database authority or automatic mutation retries.
- Shared native dialog/message/confirmation controls have explicit actions, safe cancel focus, reference-counted locking and no outside dismissal. Login/module/modal content is bounded for internal scrolling.
- Preserved the earlier inline prototype under frontend/src/app/prototype; no route exposes it. No business-module SQL/API changes or financial posting.
- Angular compiler check passed. Final production build succeeded without warnings/errors: initial bundle 348.49 kB (estimated transfer 92.58 kB), plus lazy Home 2.61 kB; output in the temporary UniversalServicesV3-m02-1-frontend-build folder. No browser/UI suite or manual pass claimed.
- No deployed migrations, database writes, account promotion, process restart, commit or push in this UI part. Existing pending tenant migration is still required before updated API/client testing.

## What is next

1. Development startup migrations are complete locally. API is running on https://localhost:7115; frontend proxy readiness returns 200. Retry company tenant-a with its existing secure web account. No automatic account promotion.
2. Start API/frontend deliberately and manually check M02.1 login, session/tenant/Admin, dialogs/keyboard/cancel and short/narrow/zoom scrolling using docs/modules/M02.1-ui-handoff.md.
3. Record owner results and fix M02.1 issues. Stop here before the next part; no owner UI acceptance has been reported.
4. After acceptance, consider M02.2 shared table/pager/form conventions and trace the canonical estate port. Later port estates → customers → audited opening balances from existing WinForms/schema, completing and owner-testing each module.

## Repository and preserved history

Repository: https://github.com/bitasolutions/CristoreUniversalServicesWeb.git — main tracks origin/main. e999c48 and 7572dba were previously published under explicit owner approval. Current backend changes are uncommitted/unpushed. Secrets, backups, raw evidence and generated output remain ignored.

The previous detailed M01.1/manual-only checkpoint is retained in docs/modules/M01.1-progress-history.md as history. Earlier plans, prototype reports and no-tests rules are superseded where they conflict with the latest owner instruction. Never drop tables/columns, erase history, edit applied migrations, activate financial posting or change the read-only desktop/salon repositories.

## Latest correction — localhost HTTPS privacy warning

Owner requested fixing https://localhost:4200. Diagnosis: Angular served an auto-generated untrusted Vite certificate rather than the already trusted ASP.NET localhost certificate. Configured explicit sslCert/sslKey paths and npm prestart preparation via tools/Prepare-FrontendHttps.ps1. Exported only the existing trusted certificate into ignored, access-restricted secrets/https; no trust-store additions or validation bypasses.

Restarted only the identified frontend server as required for this repair (current PID recorded in ignored .artifacts/https/frontend.pid). API/Worker/databases were untouched. Normal HTTPS validation succeeded and GET / returned 200 with CN=localhost, valid through 17 November 2027. Startup hook verification and configuration deduplication are complete; no browser/UI acceptance is implied. Existing pending tenant migration and owner M02.1 checks remain the next gate.

## Historical login issue — resolved by Development startup below

Owner reported SQL error 207, Invalid column name RoleName. Read-only verification confirms universal has app.Users and app.SchemaJournal with only 001_web_foundation.sql recorded; RoleName is absent. Reviewed upgrade 002_web_roles.sql SHA256: 6F0C52FA890208E2742F3EA7B5AB6806B011FA14B5628EB017895365B279C4C6. At that checkpoint, migration execution awaited authorization. The newer owner instruction below authorized Development startup application and resolved this issue.

Correction to earlier setup assumptions: read-only metadata now shows CristoreServicesManagement_Test has no app.Users, AuditEvents or SchemaJournal. Its tenant-b binding proves routing/connectivity only; authentication there needs explicit foundation provisioning before the role upgrade. Do not run migrate-file against that unmanaged/empty database or mark its web schema ready. Limit the current proposed repair to universal.

## Latest owner instruction and completed fix — Development startup migrator

Owner explicitly requested automatic migrations when the app runs in Development, adapting the salon reference. This supersedes the earlier pending-approval/manual-before-start requirement for Development. See docs/modules/development-migrator.md for source files, safeguards and configuration.

- Added SqlDatabaseMigrator and embedded numbered SQL resources; adapted the salon master-first/active-tenants sequence to SQL Server 2014 and database-per-tenant validation.
- Startup runs before listening only for Development plus DevelopmentMigrations:Enabled=true (enabled in Development settings). Production, Staging, Testing and Worker startup do not run DDL.
- Existing journals/raw hashes are preserved; application locks serialize concurrent runs; each script/checkpoint commits transactionally. Changed hashes, ambiguous/unmanaged schemas and mismatched bindings fail startup. Existing older dbo journal baselines remain supported.
- Focused startup tests initially passed 7/7. Full final backend suite passed **56/56, 0 failed/skipped**, including the added legacy-journal/unmanaged-schema case. Full solution build succeeded with **0 warnings/errors**. Isolated synthetic fixtures retained; no UI suite run.
- Ran the newly built Development API under the owner's authorization. Master now journals 0001/0002; universal now journals 001_web_foundation and 002_web_roles; the previously empty Test now journals its additive web foundation and roles in app.SchemaJournal.
- Verified RoleName column length 100 bytes in both tenant app.Users tables; normal HTTPS readiness returned 200 directly and through https://localhost:4200/health/ready. No credential login attempts or business/financial transactions were generated in the deployed databases.
- No account seeds, Admin promotion, legacy password changes, data imports, dropped tables/columns or edited applied migration files. Test has **zero web users**: its tenant-b account must be provisioned deliberately before login there.
- Development API is running from temporary UniversalServicesV3-startup-migrator artifacts, PID 39580; stdout/stderr/PID under ignored .artifacts/dev-api. Frontend/Worker were not restarted in this part. Stop the existing API deliberately before launching another on its ports.
- Shared rules and development instructions now record automatic Development migrations; no additional approval is needed each startup. Production migration execution still remains an explicit operator action.

Current next action: reload https://localhost:4200 and retry tenant-a login; continue the owner M02.1 manual checklist. No owner UI acceptance recorded; no commit/push performed.
