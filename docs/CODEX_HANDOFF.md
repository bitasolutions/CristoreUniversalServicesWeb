# Handoff for Codex — 21 December 2026 (EAT)

Read this first, then the files the project already requires: `AGENTS.md`, `docs/MODERNIZATION_RULES.md`, `docs/UI_RULES.md` and `PROGRESS.md`. Where this file and those rules differ, those rules and the owner's newest instruction win.

## 1. Where the work stands

M19.1 current checkpoint (23 December 2026): owner messaging update implemented: left options/message preview, right complete location/system clients with no client pager, estate/road/status/period/search/balance/channel filters, SMS/WhatsApp consent flags/selection helpers, default selected-template preview and focused-client personalization. Literal custom mode sends without a template/current-year balance row; financial-token templates still require authoritative current-year values. Owner clarified WhatsApp eligibility display only; actual sends remain SMS. Final focused backend 40/40, solution build 0 warnings/errors, strict TypeScript/Angular development build passed (five existing font warnings); internal DB count0. Tenant020_messaging_customers_custom_text.sql is pending on deployed databases and was applied only in deleted fixtures;019 preserved. No live sends/deployed business writes/restart/commit/push; owner config/prior work preserved. Current gate: owner UI checks in modules/M19.1-messaging-workspace-handoff.md. Collections by date remains next, unstarted. Older current checkpoints/scope exclusions below are historical.

M19 current checkpoint (23 December 2026): owner instructed next after M18 UI width fixes. Configured-SMS-API debt reminders are implemented at Messages > SMS debt reminders/Home: current-year Who owes selection, saved-template/recipient paging, exact personalized previews, explicit confirmation, consent/contact/duplicate/length safeguards, durable claims/results/history, Stop after current and explicit continuation of unattempted Pending only. No automatic retries; Accepted means API accepted, Unknown/Dispatching remain unconfirmed. Mobile-app gateway mode is explicitly unsupported here (desktop global profiles are not tenant-isolated). Final focused backend 33/33, solution build 0 warnings/errors, frontend strict type-check/development build passed (five existing font warnings), internal database count 0. Tenant019_sms_reminders.sql is pending on deployed databases; applied only in deleted fixtures. No master migration, live send, deployed business write, service restart, commit or push; owner settings/prior work preserved. Current gate: owner UI checks in modules/M19-sms-reminders-handoff.md. Collections by date is next, not started. Prior checkpoint/next statements below are historical.

M18 current checkpoint (23 December 2026): owner accepted current Billing balances filtered by payment period and authorized remaining modules one by one. Who owes reports are implemented at Customers > Billing > Who owes/Home card, with authoritative full-scope totals, period/year/estate/search/balance filters, server sorting/15-row paging, Estate grouping and complete PDF/Excel. Focused backend 24/24, solution build 0 warnings/errors, frontend type-check/build and offline XLSX regressions passed; internal DB count 0. No new migration/live financial write/restart/commit. Current gate: owner UI/PDF/Excel retest using modules/M18-who-owes-handoff.md. Bulk SMS is authorized next after this UI gate, then collections by date; neither started. No live sends for verification. Older source-pending/current checkpoints are superseded.

M17 current checkpoint (22 December 2026): owner authorized next part after M16. Excel export for individual yearly statements and estate batches is implemented using existing complete reads, Summary/Entries sheets, typed signed numeric money and literal identifiers/dates. Frontend strict type-check/build and offline XLSX serialization/XML checks passed; no browser/Excel acceptance recorded. No backend/API/schema change or SQL rerun; no migration/live write/restart/commit. Current gate: owner UI/Excel/PDF regression using modules/M17-statement-excel-handoff.md. No specific prior UI checklist outcomes were supplied. Next recommendation after acceptance: documented legacy Who owes yearly/half-yearly/quarterly pending/balance reports; not started. Earlier next-export/current notes below are historical.

M16 current checkpoint (22 December 2026): owner authorized continue next part after M15. Bulk yearly statements by estate are implemented at Customers > Billing > Estate statements and its Home card: 15-row customer summaries, full-estate saved totals, individual drilldown and complete combined PDF with separate customer pages. Uses current estate assignment/all statuses with saved entries; no invented annual B/F. Focused M15/M16 backend 8/8, solution build 0 warnings/errors and frontend strict type-check/build passed; internal DB count 0. No migration/live write/restart/commit. Current gate: owner UI/PDF retest using modules/M16-estate-statements-handoff.md, including continuation identity and existing table-report PDFs. No specific prior UI checklist outcomes were supplied. Next separately chosen recommendation after acceptance: statement entry export to Excel; not started. Older next-batch/M15-current notes below are historical.

M15 current checkpoint (22 December 2026): owner said next/continue after Customers Syncfusion; proceeding to the recommended customer statements is authorized without asserting individual UI acceptance results. Customer statement modal and complete-year PDF are implemented from Customers row actions and Billing Actions, using saved canonical yearly entries, signed totals, separate receipt/posting dates and existing billing.read. Focused M15 backend checks **4/4 passed**; final internal database count **0**. Solution build **0 warnings/errors**; strict frontend TypeScript check and Angular development build passed (five existing font @import warnings). No migration/live write/restart/commit. Owner UI/PDF acceptance is the current gate: modules/M15-customer-statements-handoff.md. Earlier next-statement recommendations below are historical. Next recommendation after acceptance is separately scoped bulk statement printing by estate; not started.

Customers follow-up (21 December 2026): Syncfusion grid with column reordering, single-column sorting across server-paged data and Estate-only grouping implemented; shared 15-row More, filters, highlighting and dialogs retained. Focused customer backend checks **12/12 passed**, including sorting/paging/grouping and invalid sort rejection. Solution build **0 warnings/errors**; strict frontend TypeScript check and development build passed (five existing font @import warnings). No migration or deployed writes/restart. Await owner retest using modules/M04-customers-syncfusion-handoff.md; no next module started.

Latest clarification (21 December 2026): normal current-year registration/payments continue; registration code is unchanged and there is no membership freeze or migration 019. New rollover rows require an active regular customer with an immediately preceding-year row (2027 uses 2026); existing registration rows can have missing bills completed. Current-year-only API/UI checks cover regular payments, matching, direct month edits and reversals. Older unmatched receipt dates are preserved while crediting the current year. Previous-year generation/opening/charges/reversal writes are blocked; historical reads retain stored members. The three missing-2026 KijaniWaste accounts are excluded from direct 2027 rollover, without live repairs. Final full backend suite **168/168 passed, 0 failed/skipped**; internal database count **0**. Log: .artifacts/year-protection-final-full.log. Solution build and frontend strict type-check/build passed. See PROGRESS.md and modules/M14-mpesa-matching-handoff.md for details and owner retesting. No new migration, live financial write or service restart. This supersedes older any-generated-year and new-customer rollover wording below; no next module started.


Latest owner follow-up: M-Pesa defaults to unmatched payments and uses Payments/Raw messages submenu routes, with no tabs. Raw-message reads now support legacy int/bigint flags and Unicode search without DDL. Focused backend checks 15/15, solution build and frontend build/type-check passed; 0 internal databases remain. No new migration or restart. Reload frontend and deliberately restart the updated Development API before owner retesting. Details: docs/modules/M14-mpesa-matching-handoff.md, Owner follow-up.

- **Branch:** `feature/tenant-auth-ui-foundation`. The latest commit is `7eaff9f feat(M13): month-by-month billing, payment entries, Syncfusion menu`. It is a local commit and has **not been pushed**. Push only when the owner asks.
- **Left out of the commit on purpose:** `src/CristoreServicesManagement.Api/appsettings.Development.json`. It points the owner's Development API at the KijaniWaste database. Do not commit it, and do not revert it.
- **Previous module:** M14 M-Pesa receipt matching and billing posting, selected by the owner on 21 December 2026, implemented for owner UI testing. Plan: `docs/modules/M14-mpesa-matching-plan.md`; checklist: `docs/modules/M14-mpesa-matching-handoff.md`. Owner reported M13 tested and instructed continuation; M13 is accepted for progression without individual checklist outcomes supplied. Its historical checklist remains in `docs/modules/M13-regular-billing-handoff.md`.
- **Earlier modules:** M02.1 to M12 have also not been tested by the owner. Each module's checklist is in `docs/modules/`.
- **Internal verification:** final M14 full backend run **158/158 passed**; focused matching/invoice/regular-payment regressions **28/28**, including shared-code duplicate protection and stale matching history. Final internal database count is **0**, after guarded removal of one idle exact fixture; see PROGRESS.md. Full solution build passed with 0 warnings/errors; strict frontend type-check and development build passed (the existing five Google Fonts @import warnings remain). No M14 browser/UI testing was performed. Earlier M13 Edge/stub checks were historical, not live data acceptance.

## 2. Waiting on the owner (do not do these yourself unless asked)

**Previous gate (superseded by owner next-part instruction): M15 owner UI/PDF retest.** Open the statement icon in Customers or select a Billing row and Actions > Customer statement. Follow modules/M15-customer-statements-handoff.md. No new migration or restart was performed for M15. Existing M14 deployment notes below are historical; deployed migration state has not been re-inspected.

1. **Deliberate Development API startup for M14.** Tenant migration 018 is pending on deployed databases and applies through the existing Development startup runner. Earlier 016/017 deployment state was not re-inspected here; any still pending apply in sequence. No service was restarted for M14 verification. Never restart any other environment, and stop only processes you started yourself.
2. **M13 owner gate completed:** owner reported it tested on 21 December 2026 and chose M14 next. No new deployment state was reported.
3. **An open question about signing in to KijaniWaste:** copy the dev-admin account into it, or unlock peter? This is still unanswered; wait for the owner's choice.
4. **M14 owner UI testing:** use the M14 checklist, with a confirmed disposable test tenant first. Stop and fix reported issues before another module. M-Pesa matching was selected and implemented; the next unchosen recommendation is printable customer statements by year.

## 3. Ground rules that matter most day to day

- **References are read-only.** The desktop app is at `D:\project\ServicesProjects\sqlserver\UniversalServices`. The second copy is at `D:\project\ServicesProjects\sqlserver\UniversalServices-lic`. Read them and port from them, but never run, build or change either one.
- **Live databases are read-only.** `universal` and `KijaniWaste` hold real business data. Only run `SELECT` queries against them unless the owner approves a change.
- **Migrations:** each one is new, numbered, additive and compatible with SQL Server 2014. Never edit an applied migration, never drop tables or columns, and never seed or promote accounts. The one exception is the protected peter account, which is created by migration 003 and is already done.
- **Times** are East Africa Time (UTC+3), never UTC. Business dates come from `src/CristoreServicesManagement.Domain/BusinessTime.cs`.
- **Secrets:** never print or commit them. That includes `secrets/`, peter's password and the Syncfusion key.
  - The Syncfusion key lives only in `frontend/syncfusion-license.txt`, which git ignores.
  - The `prebuild` and `prestart` npm scripts run `syncfusion-license activate`, which reads that file.
- **Sample data:** no real company names.
- **UI:** a top menu and module cards, with no sidebar.
  - Forms open in modal dialogs. A click outside a dialog does not close it.
  - The page itself never scrolls; scrolling happens inside the table or dialog.
  - Do not replace the app's own Search box or pager (`app-records-pager`) with Syncfusion components.

## 4. How to build and test

**Backend tests.** The running API locks `src/*/bin`, so put the build output somewhere else:

```bash
export CRISTORE_INTERNAL_SQL_ADMIN='Server=localhost;Database=master;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
export CRISTORE_INTERNAL_SOURCE_ROOT='d:\project\ServicesProjects\sqlserver\UniversalServicesV3'
dotnet test tests/CristoreServicesManagement.Tests --artifacts-path '<a temp folder>\testbuild' [--filter BillingMonthTests]
```

- Tests marked `[InternalSqlFact]` create isolated databases named `CristoreServicesManagement_Internal_<12 hex>_Master|A|B`. These must always be dropped after the run.
- To check, count them afterwards; the answer must be 0:

  ```sql
  SELECT COUNT(*) FROM sys.databases WHERE name LIKE 'CristoreServicesManagement[_]Internal[_]%'
  ```

- Only databases matching that name pattern may ever be dropped.
- Write the failing test first: watch it fail (RED), then make it pass (GREEN).

**Frontend.** Run these from `frontend/`:

- `npm run build -- --configuration development`
- `npx tsc -p tsconfig.app.json --noEmit --noUnusedLocals --noUnusedParameters`

Stack versions:

- Angular 22, zoneless and standalone, using signals.
- Tailwind 4.
- Syncfusion 36.1.28. Every `@syncfusion/*` package is pinned to `~36.1.28`; keep them on the same version.

**Line endings.** Files in the working copy use CRLF (`autocrlf=false`). After writing a file, convert it back to CRLF. `npm install` rewrites `package.json` with LF, so restore CRLF there too.

## 5. M13 billing: what a newcomer needs to know

- **Screens.** Billing is a submenu, Customers › Billing, and has no tabs. Routes are in `frontend/src/app/app.routes.ts`.
  - `customers/billing`: Month by month (`monthly-tab.component.ts`).
  - `customers/billing/payments`: Payments (`payment-entries-page.component.ts`). The old address `customers/payment-entries` redirects here.
  - `customers/billing/generate`: Generate a year.
  - `customers/billing/runs`: Runs.
  - `billing-page.component.ts` picks the section from the route's `data.section`.
- **Month by month** is a Syncfusion grid. Its filter row has Year, Estate, Search, Balance, Period, Skipped, Freeze name & house, and Group by estate, with an Actions dropdown at the far right. The counts sit on the pager line. The year defaults to the **current** year. Generate a year defaults to **next** year during December (`defaultBillingYear`).
- **Two ways money gets in:**
  - *Receive payment* writes a `regular_payment` row (RCT number). The user must pick an unpaid month.
  - *Double-click a month* writes a `regular_month_edit` row (EDT number). It needs its own permission and a reason. It is also posted as income, with a payment mode.
  - Both write `paidtoday`, a `customer_statement` line, the `balance` month, later years' B/F, `money_movement`, and the effect rows. The full list is in the M13 handoff.
- **Entries list.** `GET /api/billing/entries` returns payments and month edits together. The optional `account=` parameter narrows it to one customer; the customer's payment history dialog (`customer-payments-dialog.component.ts`) uses that. `/api/billing/payments` has no account filter.
  - Example: a customer's 5,000 that "was missing" had been entered as a month edit, not a payment. The history now shows both kinds.
- **Migrations:**
  - `database/universal/016_desktop_sms_gateway_columns.sql`: fixes the `UseSmsGatewayApp` columns in KijaniWaste.
  - `017_billing_months_and_edits.sql`: billing months and edits.
- **Top menu** (`frontend/src/app/app.ts` and `app.html`): a Syncfusion `ejs-menu` inside an `ejs-appbar`.
  - The items are a `NavItem` tree, filtered by permission grants. A top-level group left with only one item collapses to that item.
  - Syncfusion copies the items and drops any extra fields. Icons are therefore looked up by item `id`, and a leaf's `id` is its route.
  - The current screen gets the `nav-active` class. Below 900px the menu switches to hamburger mode.
  - The AppBar must keep `overflow: visible`, or its popups are clipped.
  - Its styles are in `frontend/src/styles.css`, in the components layer.
- **Gotcha:** after the session loads, the app always navigates to `/`. A UI script has to navigate through the menu rather than load a deep URL directly.

## 6. Suggested sequence (M14 matching is implemented; await its owner test)

The owner chose item 1 after accepting M13; M14 implements individual confirmed matching with saved-name/phone suggestions. Its bulk/automatic posting remains deferred. Items 2 onward remain suggestions, not authorization to start. Confirm the next module after M14 owner testing. Each module needs a plan, the port itself, tests, a handoff doc with an owner checklist, and a stop for the owner's test.

| # | Feature | Desktop source (under `UniversalServices`) | Why this position |
|---|---|---|---|
| 1 | Match M-Pesa receipts to customers and post them as billing payments | `Frm/Payments/MatchPayments`, `Frm/Payments/FlagMatchedMpesa` (also `ProcessedMpesa`, already shown in M09) | Saves retyping payments; builds on M09 and M13 |
| 2 | Customer statement, by year, printable | `Report/StatementView`, `Frm/Invoices/StatementYear`, `Report/ReportCustomerStatement` | Customers ask for it; the data already exists in `customer_statement` |
| 3 | Who owes: yearly, half-yearly and quarterly pending, and balances | `Frm/Invoices/YearlyPending`, `HalfYearlyPending`, `QuarterLyPending`; `Report/ReportBalances`, `ReportBalancesWithMonths` | Debt follow-up |
| 4 | Bulk SMS reminders to customers who owe | `Frm/Communication/SendSms`, `CustomMessage` (templates from M08) | Needs #3 |
| 5 | Collections by date | `Frm/Invoices/PaidByDate`, `Report/ReportPaidByDate` | A simple report |

For each one:

- Compare the primary desktop source with `UniversalServices-lic`, and record which source you used and why.
- Reuse the desktop's SQL and its rules.
- Follow the structure of the existing modules:
  - a `Sql*Store` in `src/CristoreServicesManagement.Infrastructure.SqlServer`;
  - its methods on `IApplicationStore`;
  - minimal-API endpoints in `src/CristoreServicesManagement.Api/Program.cs`, with permission checks;
  - an Angular feature folder under `frontend/src/app/features/`.
