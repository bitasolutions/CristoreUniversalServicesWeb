# M16 Estate statement batches — owner UI/PDF handoff (22 December 2026)

Owner instructed continue next part after M15. Proceeded with the documented recommendation, bulk statement printing by estate. This authorizes progression without asserting individual M15 UI/PDF checklist results. M16 now awaits owner UI/PDF testing.

## Delivered

Customers > Billing > Estate statements, also reachable from its Home card. Choose a required estate and billing year; preview customer summaries with 15-row More paging, entry counts and authoritative full-estate amount/paid totals. Row eye/double-click opens the existing M15 individual statement modal for the exact customer/year. No tab, sidebar or full-page edit form was introduced.

Print estate statements fetches the whole batch independently of how many preview rows are loaded and generates one PDF. Each customer starts on a new page with the existing statement layout, saved signed entries, totals and company header. Continuation pages identify the report/customer; shared footer page numbering covers the complete PDF. Existing one-table report printing delegates to the batch renderer; document-style invoice/payment receipt rendering is unchanged.

Uses **current customer estate assignment**, matching the desktop StatementView estate filter. Includes active/inactive customers with saved entries in the selected billyear, even with no balance row. Customers with no saved entries are explicitly omitted, not given blank/artificial statements. Historical estate membership is not reconstructed. Each statement preserves M15 posting/receipt/entry date separation and decimal/sign handling. Statement totals remain saved entries only, not annual carried balances; no B/F line, gap filling, repair or financial write is synthesized.

## Source and implementation

Re-read primary StatementView.GetStatementData, estate selection handler/designer and ReportCustomerStatement amount/paid totals. Compared StatementView.cs/Designer, ReportCustomerStatement.Designer and CustomerService hashes with UniversalServices-lic: identical. Primary baseline reused. Existing M15 canonical read queries, statement report mapping, company print header, shared modal/pager/PDF preview and salon-derived renderer are adapted. No reference application was launched or modified. Scope/source plan: M16-estate-statements-plan.md.

GET /api/billing/estate-statements?estateId&year&skip&take&all requires **billing.read**; Admin needs no individual grants. Estate must be positive and year 1900–2100. Unknown estate404; missing/invalid scope400; empty scope returns zero totals/empty items. Normal preview defaults 15, cap 100 customers, with no line items in each summary. The response includes complete=false. Totals cover all customers/entries in scope.

all=true ignores paging, returns complete=true with every customer/entry and refuses **over 500 customers OR over 5000 entries** before loading all content. Refusals return400 with no-partial-batch wording. Server and client verify completeness before generating a PDF. No sequential HTTP pagination for printing or per-customer database reads: one grouped totals query, one paged/full customer-summary query and one full entry query, plus estate metadata, in a serializable read transaction. Short read locks can briefly delay concurrent writers. Account mapping uses the joined canonical customer account so legacy statement casing still follows SQL collation. Cancellation is passed to the queries.

M15 fixed statement columns and receipt lookup were extracted for reuse; individual statement endpoints retain their response/financial semantics and passed regressions. Stable customer order: nonblank house number, house number, name, account. Entries retain posting-date/id order. Existing tenant-resolved connection/grants/indexes are reused. No browser database input or shared cross-tenant batch cache.

**Files:** SqlBillingStore.EstateStatements.cs (new), SqlBillingStore.Statements.cs shared SQL, IBillingStore, contract and Program.cs GET route; EstateStatementTests.cs (new). Frontend: estate-statements.component.ts (new), statements.service.ts, PdfRendererService.renderTableReports, route/top menu/Home card. Existing statement-pdf.ts mapping is reused.

**Migrations:** none for M16; no schema/procedure/view/grant change. Earlier M14 migration018 deployed state was not re-inspected. No deployed database write, service restart, commit or push. Owner Development configuration and prior uncommitted work are preserved.

## Verification and limits

Focused M15/M16 backend checks **8/8 passed**, including exact estate/year, historical/all-status/no-balance customers, signed decimals, More/full scope and individual equivalence, lower-case legacy statement accounts, empty/invalid/missing scopes, anonymous/ordinary/Admin authorization, over 500 customers and 5000 entries refusal, same estate id across isolated tenant databases and current-estate selection after a synthetic move. One initial cap-fixture setup used an overlength phone; corrected to canonical 10-character synthetic numbers, without changing production code/schema. Final internal database count **0**.

Solution build **0 warnings/errors**. Strict frontend TypeScript check and Angular development build passed (five existing font @import warnings). Logs: .artifacts/m16-build.log, .artifacts/m16-statement-tests.log, .artifacts/m16-frontend.log. Outputs: .artifacts/m14-solution and .artifacts/m16-frontend. No browser/UI/PDF visual suite was run; owner acceptance remains pending. Earlier full-suite results are historical; this bounded addition used focused statement regressions.

Oversized estates remain previewable and individual M15 statements remain available (their existing 5000-entry limit still applies). Automatic splitting, subset selection, background jobs, file storage, statement sending and exports are not implemented in this part. The PDF has per-customer totals, not an extra batch financial-balance calculation.

## Owner testing

1. Deliberately load the updated Development API/frontend; no restart was performed here. Use a confirmed disposable tenant. No new migration is required for M16; existing pending Development migrations follow normal startup policy.
2. Open Customers > Billing > Estate statements (or Home card). Choose an estate and year. Check all-status inclusion, omission of customers without entries and current-estate scope. Historical reads must not change prior-year lists/balances.
3. Compare summary totals and signed decimals with individual statements. With more than 15 customers, More loads15 at a time while full-estate totals stay fixed. Change estate/year and confirm paging resets, errors are clear and old responses are not displayed for the new scope.
4. Open a row statement via eye/double-click; check exact account/year and its existing preview/print behavior. Check billing.read-only access, Admin without individual grants and hidden navigation/API refusal without billing.read.
5. Print before loading every summary row. Confirm the PDF contains **every** eligible customer and entry, in the preview order, each customer on a fresh page. Verify customer identity on continuation pages, year/estate, raw receipt and posting dates, signed values, per-customer totals, masthead, footer numbering, long comments and download/print. There must be no blank/artificial statements or partial batch.
6. Check oversized-batch refusal clearly produces no PDF. Check empty estate/year, missing options/error retry, short/narrow/zoom internal scrolling, shared modal X/Close/Escape and no outside dismissal. Recheck a single M15 statement and another existing table-report PDF because their renderer delegates to the new shared method. Invoice/payment document receipts retain their existing renderer path.

Next recommendation after owner acceptance: separately scoped statement entry export to Excel, using the same saved yearly scope. Not started. No next module should start automatically.