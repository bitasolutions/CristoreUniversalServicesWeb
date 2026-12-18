# Cristore Services Management

> Updated owner workflow (18 December 2026): internal backend tests are authorized on isolated databases. Continue verified backend foundation parts; stop for the owner at the UI handoff. Older manual-only gates below are historical where they conflict. See PROGRESS.md and docs/modules/M01.2-backend-plan.md.


Repository: [bitasolutions/CristoreUniversalServicesWeb](https://github.com/bitasolutions/CristoreUniversalServicesWeb).

A modernization workspace for the existing UniversalServices WinForms application. Port its working code and existing SQL Server 2014 schema part by part into .NET 10 API/Worker hosts and an Angular/Tailwind frontend. Use Dapper. The desktop repository remains read-only; this is not a wholesale business implementation/schema replacement.

The backend now resolves tenant-code login through a dedicated master registry and binds secure cookie sessions to one isolated tenant database. Development connection references are in src/CristoreServicesManagement.Api/appsettings.Development.json: Master, TenantOne (universal), TenantTwo (CristoreServicesManagement_Test). Development API startup now applies pending master/tenant migrations automatically, including 002_web_roles.sql. Production uses explicit operator deployment; see docs/modules/development-migrator.md. The frontend now includes tenant-code login, horizontal navigation/module hub and shared dialogs; M02.1 awaits owner manual testing. Canonical legacy business-module ports remain pending.

Internal backend tests are authorized on fresh isolated databases; the owner resumes manual testing at the UI handoff. Keep additive numbered migrations, preserve all tables/columns/history, and use trusted tenant Admin without individual grants. Angular/Tailwind UI uses top navigation/cards, non-dismissible modals and internal scrolling. Billing/payments and external dispatch remain gated. See [current progress](PROGRESS.md) and [backend/UI handoff](docs/modules/M01.2-backend-handoff.md).

- [Codex and agent instructions](AGENTS.md)
- [Claude Code entry point](CLAUDE.md)
- [Modernization rules and delivery workflow](docs/MODERNIZATION_RULES.md)
- [UI rules and owner reference images](docs/UI_RULES.md)
- [Current checkpoint](PROGRESS.md)
- [M02.1 UI manual handoff](docs/modules/M02.1-ui-handoff.md)
- [M01.1 routing manual handover](docs/modules/M01.1-routing-handoff.md)
- [M01.1 quick manual setup](docs/modules/M01.1-quick-start.md)
- [Recommended module sequence](docs/RECOMMENDED_PHASES.md)
- [Read-only reference/reuse map](docs/REFERENCE_REUSE.md)
- [Local setup and commands](docs/local-development.md)
- [Database discovery findings](docs/database-findings.md)
- [Validation evidence](docs/validation.md)
- [Foundation design](docs/foundation-design.md)
- [Modernization plan](Modernization-plan.md)

Database backups, raw exports and local secrets are intentionally ignored by Git. Treat the local evidence directory as confidential; it contains original module/job definitions and reconciliation aggregates. The generated development administrator password is in `secrets/dev-admin-password.txt`; no default password is shipped.





