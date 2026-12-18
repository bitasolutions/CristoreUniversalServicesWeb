# Cristore Services Management

Repository: [bitasolutions/CristoreUniversalServicesWeb](https://github.com/bitasolutions/CristoreUniversalServicesWeb).

A modernization workspace for the existing UniversalServices WinForms application. Port its working code and existing SQL Server 2014 schema part by part into .NET 10 API/Worker hosts and an Angular/Tailwind frontend. Use Dapper. The desktop repository remains read-only; this is not a wholesale business implementation/schema replacement.

Current prototype Development configuration connects to the previously added `app` schema inside local database **universal**; its legacy `dbo` data remains unchanged. The connection is saved in `src/CristoreServicesManagement.Api/appsettings.Development.json`. This prototype is not a completed canonical business-module port or a database-per-tenant implementation. Preserve existing objects and tests; no destructive cleanup.

Current owner rules: no added/run automated tests; owner manual acceptance after each module; additive numbered migrations with no dropped tables/columns; no sidebar or page scrolling; modal forms without outside-click dismissal; one public URL with an isolated database per tenant; trusted tenant Admin has full access without individual grants. Billing, payments, financial migration and external dispatch remain gated. The existing prototype does not yet meet all of these requirements.

- [Codex and agent instructions](AGENTS.md)
- [Claude Code entry point](CLAUDE.md)
- [Modernization rules and delivery workflow](docs/MODERNIZATION_RULES.md)
- [UI rules and owner reference images](docs/UI_RULES.md)
- [Current checkpoint](PROGRESS.md)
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





