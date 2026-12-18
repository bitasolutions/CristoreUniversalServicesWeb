> Latest owner instruction: seed Admin/User roles and one protected peter administrator per tenant through migration initialization, including future tenants. Peter must change his password on first login, is visible only to himself, may change only his own password, and has a permanent Admin role. This explicit seed supersedes older no-account-seeding wording. Never reset his password on replay.

# Claude Code project entry point

> Latest owner instruction: run migrations automatically when the API starts in Development and reuse/adapt the salon migrator. This explicitly authorizes Development startup schema upgrades, superseding older no-startup-DDL/pending-approval wording for that environment. Keep production and Worker startup DDL disabled, preserve numbered scripts/checksums and tenant database isolation, and never auto-promote or seed accounts.


> Current owner instruction (18 December 2026): internal backend tests are authorized. Continue backend foundation parts after successful internal verification; the owner resumes manual testing at the UI handoff. Use isolated test databases, preserve existing business data and do not apply pending migrations to deployed databases or restart services merely for verification. This instruction supersedes older manual-only test/gate wording below; UI acceptance remains with the owner.

Read and follow **AGENTS.md**, **docs/MODERNIZATION_RULES.md**, **docs/UI_RULES.md** and **PROGRESS.md** before acting. These are shared instructions for Claude Code and Codex. Current owner instructions supersede older plans and reference-project guidance.

In particular:

- Port the existing WinForms implementation and existing tenant schema in small modules; do not rebuild parallel business models.
- Internal backend tests are authorized on fresh isolated databases. Preserve existing checks, build/type-check changes, and record actual results. The owner resumes manual testing at the UI handoff.
- Verify one backend part at a time, continuing foundation dependencies after internal success. Hand over at the UI boundary; complete and owner-test UI/business modules before moving on.
- Database changes are new numbered, additive migrations. Never drop tables/columns or edit applied migrations; do not execute scripts without an owner request.
- Angular/Tailwind: top menu and module cards, no sidebar, modal forms, no outside-click dismissal and no page/document scroll; scrolling stays inside the active screen/table/dialog.
- One application URL, separate database per tenant. Server-enforced isolation is mandatory.
- Admin has full access within its tenant without individual permission grants; ordinary users require permissions. Admin does not bypass security or tenant boundaries.
- Reuse the read-only desktop and salon reference code as documented. Do not stop/restart apps or change reference projects just to check a build.
- Additional read-only desktop source: `D:\project\ServicesProjects\sqlserver\UniversalServices-lic`. Compare it with the primary UniversalServices repository for the active module and document the chosen source/differences; do not execute or modify either reference.

Use `docs/RECOMMENDED_PHASES.md` for sequencing and `docs/REFERENCE_REUSE.md` for reusable frontend patterns. The older foundation and automated validation records are historical, not authorization for further rewrites, tests or migrations.
