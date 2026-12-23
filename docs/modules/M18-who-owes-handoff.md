# M18 Who owes and balances — owner UI handoff (23 December 2026)

Owner authorized Who owes reports, bulk SMS reminders and collections-by-date one by one. After the source distinction was explained, owner replied ok to the recommended current-billing balance. Implemented this first module; SMS and collections remain queued, not started. UI acceptance is not inferred from the source choice.

## Delivered and financial source

Owner follow-up: the Group by estate control now expands into the freed toolbar space, with a wider minimum and a single-line label; the checkbox stays a compact square. Grouping behavior is unchanged. Frontend build passed (five existing font warnings); log .artifacts/m18-group-width.log.

Owner UI follow-up (23 December 2026): Who owes search now uses half its previous flexible width and half its former minimum width; filtering behavior is unchanged. Frontend development build passed (five existing font warnings), log .artifacts/m18-search-width.log. Visual acceptance remains with the owner.

Customers > Billing > Who owes, plus a Home card. Current year/Owing/All periods defaults. Filters: year 2000–2100, estate, name/account/phone/house search, Monthly/Quarterly/Half-yearly/Yearly, Owing/Clear-credit/All. Syncfusion table supports column reordering/resizing, single-column server sorting and Estate-only grouping. The shared pager loads 15 rows at a time. Full-scope owing, credit, net balance and paid totals remain independent of loaded rows. Eye/double-click opens the existing read-only customer statement for the selected account/year.

**Balance = B/F + charges × months due − sum of saved monthly payments**, exactly as the accepted Billing screen. Reuses MonthlyCte; the only shared-query addition exposes its existing Paid value. Closed years use 12 months, current year uses the current EAT month, future years use 0 months/no future charges. StartingMonth gates charges, not saved prepayments. Credits and signed payments remain intact. No legacy year-specific doubling/2023 adjustments are reintroduced. Period is the customer's current payment setting and only filters the list; it does not change the financial calculation. NULL period is treated as Monthly, consistent with the displayed default.

Estate filtering uses the selected annual balance row, preserving that list's estate. Historical years retain stored rows for customers now inactive; current/future years show active customers as Billing does. Each balance row is preserved; counts are records/balance rows, not an assumption of unique customer accounts. Missing rows are not created or treated as proof everyone paid. Legacy annualbalances/semiannualbalances/quarterlybalances stored period totals are not used or changed.

## Source trace and adaptation

Inspected primary YearlyPending/HalfYearlyPending/QuarterLyPending forms/designers, InvoicingService period queries and GeneralList BaseSql/Balances, period models and ReportBalances/WithMonths designers. Twelve relevant source files matched -lic hashes; primary reused. Separate saved period tables cannot silently replace the ledger updated by current M13/M14 payments. Owner's approved adaptation uses the accepted monthly calculation and period filters. The desktop AnnualBalances query omitted the year predicate; the new report always enforces selected year. Desktop inline editing is deliberately not carried into a read-only report; guarded current-year payment/month edits remain in Billing.

## API, files and limits

GET /api/billing/who-owes?year&estateId&search&balance&period&skip&take&all&sort&descending&groupByEstate requires existing **billing.read**. Trusted tenant Admin needs no individual grants. Existing server-resolved tenant connection is reused. Unknown sort/filter fields and invalid scopes return400; unknown selected estate400; a valid empty scope returns zero totals/empty rows.

Server sorting maps only known columns to fixed SQL expressions; request values never become SQL identifiers. Default estate/natural-house/name/account/row-id order is stable. Grouping keeps estates together. Paged reads default 15/cap 100; all=true ignores paging and returns one complete consistent read. Rows and totals share a serializable read transaction; short read locks may delay concurrent writes briefly. Complete outputs over 5,000 rows are refused with no partial-report wording; narrow estate/search/period filters. No per-customer request loop or invented total.

PDF and Excel request all=true, never just the loaded rows, and reject incomplete/duplicate-row responses. PDF includes selected-year/cutoff/as-of/estate/period/balance/search metadata, all rows and server totals. Excel uses the shared literal-text/numeric builder from M17, including monetary precision refusal, frozen headers/filter range and full-scope fixed totals. It includes billing year and canonical balance-row id, signed values and text identifiers. Excel filtering does not recalculate totals. No B/F/backfill/history repair, external send or financial write.

Backend: SqlBillingStore.Debt.cs; MonthlyCte Paid projection in SqlBillingStore.Monthly.cs; BillingDebt contracts, IBillingStore.WhoOwes and Program.cs GET route. Tests: WhoOwesTests.cs.

Frontend: who-owes.component.ts/service.ts/pdf.ts/workbook.ts; top menu/routes/Home card. Reuses shared statement/PDF/Excel components. statement-workbook.ts now exposes its existing worksheet/money helpers with a caller-provided description; prior statement exports are regression-checked. tools/Verify-StatementExcel.cjs also checks the new debt workbook. Async guards discard destroyed/stale outputs; controls and duplicate output actions are blocked while working. No page scrolling is introduced; the grid/modal body scrolls internally.

**Migrations: none.** No019 is needed: existing monthly tables/grants support the approved source. No schema/procedure/view or financial-rule change to persistence. Earlier018 deployment state not re-inspected. No live financial write, service restart, commit or push. Only read-only legacy schema metadata was inspected; owner Development configuration and prior uncommitted work are preserved.

## Verification

**24/24 focused backend checks passed**: five new Who owes cases plus 19 existing Billing/BillingMonth regressions. New checks compare each row directly with Billing; exercise owing/zero/credit, all four periods and NULL-period default, natural ordering/stable pages/full totals, complete output ignoring skip/take, search/literal wildcard, sorting/invalid inputs, historical inactive members, no old-year doubling, future cutoff/Nairobi New Year boundary, no changed BF history, missing rows, permissions/Admin and identical accounts in isolated tenant databases. Oversized 5,001-row output is refused while preview remains pageable. First new-query run caught a missing SQL-fragment separator; corrected and passed before UI work.

Solution build **0 warnings/errors**. Strict frontend TypeScript check/development build passed (five existing font @import warnings). Offline actual-writer XLSX checks passed for M18 complete/signed numeric debt/BF/paid/server totals, year/row-id identifiers, literal markup text, filters/freeze and partial refusal, alongside existing M17 exports. Synthetic artifacts .artifacts/m18-who-owes-check.xlsx and m17-workbook-check.xlsx. Final internal database count **0**. Logs: .artifacts/m18-build.log, m18-debt-tests.log, m18-frontend.log and m18-workbook-check.log. Outputs: .artifacts/m14-solution and .artifacts/m18-frontend.

No full-suite rerun, browser/UI suite or PDF/Excel visual acceptance is claimed. Owner manual acceptance remains pending.

## Owner checks

1. Load the updated API/frontend deliberately; no service was restarted here. Use a confirmed disposable tenant. No new migration is required for M18; any earlier pending Development migrations follow the existing startup policy.
2. Open Customers > Billing > Who owes. Compare a few current-year balances directly with Month by month. Confirm B/F, StartingMonth, all saved payments, credits and current-month cutoff. Choose Quarterly/Half-yearly/Yearly and confirm only the customer list changes, not the calculation.
3. Test Owing, Clear/credit and All, estate/search, year changes, natural house sorting, every allowed header sort, drag ordering, Estate grouping and More. Totals must cover the complete matching scope; group counts cover loaded rows only. Empty/missing-billing states must not claim everyone paid.
4. Check a historical year including a customer now inactive, a mid-year starter and a future year (no future charges). Historical reports are read-only and cannot change prior lists, balances or payment history. Period is the current customer setting; estate is the annual row's estate.
5. Open statement details via eye/double-click and verify exact account/year. Test users without billing.read, a billing.read user and Admin without individual grants. No edit/payment/send action is present on this screen.
6. Print/export before loading every row. Verify complete selected scope, identity/year/filter metadata, server totals, signed credit values, customer-row order, PDF multipage headers/footer and Excel typed money/text identifiers/row ids. Over5,000 rows must refuse rather than truncate. Recheck existing individual/estate statement Excel exports and PDFs after the shared helper reuse.
7. Check short/narrow/zoom internal scrolling, modal X/Close/Escape/no backdrop dismissal, filter resets and late-response/output behavior on navigation. Actual PDF/Excel visual results remain for the owner.

Next authorized part after this UI gate: bulk SMS reminders based on these current billing balances, with recipient/message preview and explicit sending controls. No live send is authorized merely to verify it. Collections by date follows afterward. Neither next part has started.