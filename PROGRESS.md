# Progress — where we are and what is next

Updated: 18 December 2026. Shared checkpoint for Codex and Claude Code. Read AGENTS.md, CLAUDE.md and docs/MODERNIZATION_RULES.md first. Update this file at the end of each work session and whenever the active part or owner acceptance changes.

## Where we are

**Current phase: M01 — tenant, authentication and permission foundation.**
**Current part: M01.1 — tenant registry/database routing implemented; ready for owner manual setup and testing.**
**Next action: owner manual checks in docs/modules/M01.1-routing-handoff.md. M01.2 login/session integration waits for acceptance.**
**Owner manual acceptance: no modernized implementation part accepted yet.**

The project has an earlier working web prototype, not a completed WinForms port. The owner has clarified that existing WinForms code/business schema must be reused with minimal compatible changes. The module sequence and manual acceptance gates now govern all work.

| Area | Current status | Next action |
|---|---|---|
| Shared agent rules and references | Recorded; owner UI images preserved | Keep current while working |
| Desktop source comparison for login | Five corresponding login/user files are identical in UniversalServices and UniversalServices-lic | Reuse the primary source, documenting security adaptations |
| Tenant routing infrastructure | M01.1 implemented and compiled; master migration pending; no runtime acceptance | Owner sets up catalog/two tenant bindings and checks routing using the handoff |
| Authentication | Prototype cookie login exists; no tenant-bound session | M01.2 after M01.1 owner acceptance |
| Admin/permissions | Prototype grants exist; role-based Admin bypass is missing | M01.3 trusted tenant role and centralized Admin-or-grant decision |
| Shared UI shell | Prototype only; final menu/cards/modals/internal scrolling pending | M02 after the appropriate foundation is accepted |
| Estates, customers, opening balances | Prototype app tables exist; canonical legacy ports not complete | Port separately as M03, M04 and M05 |
| Billing/payments/external dispatch | Gated; no modernized port accepted | Only after preceding modules and business rules are accepted |

## Completed in the current session

- Implemented tenant registry/resolver/context/connection-factory infrastructure, adapting the inspected salon patterns while removing default database fallback.
- Context is request-scoped and cannot switch tenants. Each new connection rechecks active registration/binding version and verifies the actual SQL server/database identity.
- Prepared master 0001_tenant_registry.sql: catalog, registry-change audit, reader role and constraints; no tenant/business changes or seeds. Added explicit migrate-master and read-only tenant-route operator commands.
- Registered services in API dependency injection without enabling header-selected routing for current cookies or changing login/business behavior. No frontend changes.
- Compiled the solution into the separate temporary UniversalServicesV3-m01-1-build folder: succeeded with 0 warnings and 0 errors. No automated tests were added/run and no test files changed.
- No migrations/routing commands/live SQL were executed. No databases were provisioned, no services stopped/restarted, and no reference repository was changed.
- Manual setup, precise commands and pending acceptance cases are in docs/modules/M01.1-routing-handoff.md.

## What is next

**Owner manual setup/testing of M01.1**, then corrections if needed. This is the current stop point.

1. Choose/provision the dedicated master database and two owner-controlled tenant database bindings; supply initial tenant codes and protected connection references.
2. Apply the prepared master migration only when you explicitly choose, configure the read-only registry identity and tenant connection references, and use the read-only route command/checklist.
3. Check known/missing/unknown/disabled tenants, target mismatch, unique database bindings, registry auditing, immutable per-operation context and checksum replay.
4. Record owner results/issues and accept this part. Compilation is not runtime/manual acceptance; no current claim of end-to-end tenant isolation.
5. Only after acceptance begin M01.2 tenant-bound login/session integration. Trusted Admin authorization follows as M01.3. Business-module ports remain later parts.

Current HTTP login and business endpoints still use their existing configured Application connection. The routing services are not wired to cookie authentication until M01.2; no header can select a tenant database through this new infrastructure. The Worker remains heartbeat only.

## Existing baseline to preserve

The workspace contains .NET 10 API/Worker projects, Dapper stores, Angular/Tailwind prototype, Swagger/health endpoints and secure cookie login. Development currently connects to universal using previously added app tables. The frontend HTTPS/proxy startup issue was corrected earlier. Those earlier checks are historical facts, not current owner acceptance.

Earlier app tables, the local administrator and automated tests remain present. Do not remove them, edit applied migrations, copy more prototype business data into canonical legacy tables, or treat parallel app business models as approved ports. The Worker currently logs heartbeat only. The desktop repository and its existing dbo data were not replaced.

## Non-negotiable workflow

- Modernize/port existing code and tenant schema; no wholesale rewrite. Work only in UniversalServicesV3.
- Read-only sources: UniversalServices, UniversalServices-lic and the relevant CristoreSalonSpa frontend/backend patterns listed in docs/REFERENCE_REUSE.md.
- No added/run automated tests. The owner performs manual verification; preserve existing tests. Build/type-check code changes using separate temporary output.
- One bounded module/part at a time. Ready for manual testing is not Accepted; move on only after the owner's result/instruction.
- New numbered additive migrations only. Never drop tables/columns, truncate history or edit applied scripts. Execution requires an explicit owner request.
- One public URL, separate database per tenant. Trusted tenant Admin has full access without individual permission grants, but cannot bypass tenant/security/business boundaries.
- Angular/Tailwind, top menu/module cards, no sidebar, modal entry/details, no outside-click dismissal, no document scrolling; bounded panels/tables/dialogs scroll internally.
- No automatic service restart, live SQL experiments, commit/push or unrelated changes for verification. Financial migration/posting and external dispatch remain gated.

## Acceptance log

| Part | Evidence/state | Owner result |
|---|---|---|
| M00 rules/reference alignment | Documentation recorded | Requirements supplied/confirmed by owner; no implementation acceptance implied |
| M01.0 source trace/plan | docs/modules/M01-tenant-auth-permissions.md | Owner said ok to begin M01.1; no runtime acceptance involved |
| M01.1 registry/routing | Implemented; build passed; migration pending; handoff in docs/modules/M01.1-routing-handoff.md | Ready for owner manual setup/testing; not accepted |

Next session: read the owner M01.1 manual results, fix that part if needed and update acceptance before any M01.2 implementation. Do not rerun old foundation plans or automated suites.



## Repository and latest owner request

Owner supplied https://github.com/bitasolutions/CristoreUniversalServicesWeb.git and requested repository setup, then the next part. The remote was empty on inspection. This workspace now has a local main branch and origin remote; initial publication is being prepared. SQL migration bytes are preserved through .gitattributes, and local secrets/evidence/build output remain ignored.

The owner asked how to perform M01.1 manual checks; no pass/acceptance was reported. A copy-and-run owner guide is in docs/modules/M01.1-quick-start.md. Setup/migration/route commands remain unexecuted by the agent. M01.2 stays pending that acceptance; do not treat repository setup as module acceptance.

Repository publication checkpoint: local origin/main initialization and staging are prepared. Automatic approval review rejected the combined commit/push because the 112-file source/documentation snapshot (including legacy discovery/modernization docs) needs explicit payload/destination approval. No commit/push was performed. Private evidence, password files, backups and generated output are excluded. Reviewable staged payload is in ignored .tools/publish-manifest.txt. Owner approval is pending; do not retry publication indirectly or infer M01.1 manual acceptance from repository work.

Owner subsequently explicitly approved publishing the reviewed 112-file source/documentation payload to https://github.com/bitasolutions/CristoreUniversalServicesWeb.git, with private evidence/secrets/backups/generated files excluded. Initial commit/push is now authorized; record the actual publication result after Git completes. M01.1 manual testing remains pending and separate from publication approval.
