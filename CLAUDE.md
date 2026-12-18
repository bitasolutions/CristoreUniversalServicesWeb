# Claude Code project entry point

Read and follow **AGENTS.md**, **docs/MODERNIZATION_RULES.md**, **docs/UI_RULES.md** and **PROGRESS.md** before acting. These are shared instructions for Claude Code and Codex. Current owner instructions supersede older plans and reference-project guidance.

In particular:

- Port the existing WinForms implementation and existing tenant schema in small modules; do not rebuild parallel business models.
- Do not add automated tests or run suites. The owner tests manually; preserve existing tests. Build/type-check code changes.
- Complete one module, hand over manual steps and wait for owner acceptance before moving on.
- Database changes are new numbered, additive migrations. Never drop tables/columns or edit applied migrations; do not execute scripts without an owner request.
- Angular/Tailwind: top menu and module cards, no sidebar, modal forms, no outside-click dismissal and no page/document scroll; scrolling stays inside the active screen/table/dialog.
- One application URL, separate database per tenant. Server-enforced isolation is mandatory.
- Admin has full access within its tenant without individual permission grants; ordinary users require permissions. Admin does not bypass security or tenant boundaries.
- Reuse the read-only desktop and salon reference code as documented. Do not stop/restart apps or change reference projects just to check a build.
- Additional read-only desktop source: `D:\project\ServicesProjects\sqlserver\UniversalServices-lic`. Compare it with the primary UniversalServices repository for the active module and document the chosen source/differences; do not execute or modify either reference.

Use `docs/RECOMMENDED_PHASES.md` for sequencing and `docs/REFERENCE_REUSE.md` for reusable frontend patterns. The older foundation and automated validation records are historical, not authorization for further rewrites, tests or migrations.
