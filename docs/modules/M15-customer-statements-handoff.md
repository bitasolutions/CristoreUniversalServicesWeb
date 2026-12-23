# M15 Customer statements by year — owner UI/PDF handoff (22 December 2026)

Owner said next after Customers Syncfusion, then continue. This authorizes progression to the previously recommended customer statements; individual UI acceptance/checklist outcomes were not supplied. M15 now awaits owner UI/PDF retesting.

## Delivered and source reuse

Customers list: each row has a statement icon for users with billing.read. Billing > Month by month: select a customer, Actions > Customer statement (view and print), initialized to the viewed year. Both open the same read-only modal, not a separate form/page. Current EAT year is the default from Customers; the selector includes saved historical years and the initial year. Inactive customers and customers without a balance row can have their saved statements read.

Reused primary desktop Report/StatementView.cs and Designer; Report/ReportCustomerStatement.cs and Designer; Models/customer_statement.cs; CustomerService.cs statement writes. All six matched the -lic copy by hash; primary remains baseline. Canonical account + billyear selection, stored amount/paid (including negative corrections/reversals), number/reference/comment, posting/entry dates and report totals are preserved. No reference application was launched or changed. Detailed plan: M15-customer-statements-plan.md.

Desktop combines its date with the provider's transaction_date text. Web shows saved Posting date, Entry date and the original provider Receipt date separately, without locale parsing. One aggregate receipt lookup per statement row avoids multiplying financial entries if a legacy variant permits duplicate codes. Current standard schema enforces a unique receipt-code index; multiple matches are flagged with no arbitrary date selected. The first synthetic fixture incorrectly inserted duplicate codes and was corrected to respect that index; no index or production constraint was changed. The tests cover shared receipt references and invalid/raw date text under the existing schema, not a duplicate-index schema variant.

Totals cover all saved statement entries for the selected billing year, even when only 15 rows are loaded. They are not the annual balance: no brought-forward row, running balance, invoice-ledger entry or historical repair is synthesized. Existing canonical entries may therefore differ from the annual balance; the UI/PDF directs users to Billing for annual carried balances. Source statement filtering uses billyear even when posting date falls in another year.

## API, files and migrations

- GET /api/billing/statements/{account}/years returns the customer's saved billing years (1900–2100, newest first).
- GET /api/billing/statements/{account}?year&skip&take&all returns customer metadata, entries, total count, full-year totalAmount and totalPaid. Normal paging defaults to 15 and caps at 100. all=true returns the complete year, capped at 5,000; larger print requests fail with 400 and explicit no-partial-statement wording. The client also refuses a partial response.
- Both require existing billing.read. Trusted tenant Admin retains access without individual grants; customers.read alone does not grant statements. Existing server-resolved tenant connections are used, with no browser database input or tenant fallback. Missing customer returns 404; empty years return zero totals/empty rows without creating anything.
- Statement rows, customer metadata and totals share a short serializable read transaction so a complete print represents one consistent read. Deterministic order: stored posting date then statement id. Shared statement account/year indexes are reused. Read locks can briefly delay concurrent updates; no persisted write is made.
- New backend: SqlBillingStore.Statements.cs, contract records, IBillingStore methods and Program.cs GET routes. Coverage: CustomerStatementTests.cs.
- New frontend: statements.service.ts, customer-statement-dialog.component.ts and statement-pdf.ts. Entry points: customers.component.ts and monthly-tab.component.ts. Existing shared modal, records pager, company print-header and PdfRendererService/PdfPreviewDialogComponent are reused. Async response guards discard closed/switched statements and prints. Refresh reloads years and rows; More detects changed totals and requests a refresh.
- **No migration for M15.** Existing runtime SELECT grants and tenant indexes suffice; no schema/procedure/view change. Migration 018 belongs to earlier M14 work; its deployed state was not re-inspected. No deployed financial writes, service restarts, commit or push. Owner appsettings.Development.json remains preserved.

## Verification

Focused M15 backend checks **4/4 passed**; final internal database count **0**. Solution build **0 warnings/errors**; strict frontend TypeScript check and Angular development build passed (five existing font @import warnings). No browser/UI/PDF visual test was run; owner acceptance remains pending. Logs: .artifacts/m15-build.log, .artifacts/m15-statement-tests.log and .artifacts/m15-frontend.log. Build outputs: .artifacts/m14-solution and .artifacts/m15-frontend. Earlier full-suite results are historical; this bounded read-only module uses focused checks.

Backend cases: exact account and billing year, inactive/no-balance customer, 18-row two-page statement with 2-decimal and signed values, shared receipt references, preserved raw/unparseable provider date and null entry/comment, full-year totals independent of page, complete-print request ignoring paging, unchanged canonical history, historical/empty years, invalid year/missing account, anonymous/ordinary/Admin permissions, 5,001-row print refusal/page cap and same-account tenant fixtures returning separate years/amounts. Synthetic databases are disposed after verification.

## Owner checks

1. Deliberately load the updated Development API/frontend; no automatic restart was done here. Confirm a disposable tenant first. No new migration is required by this module; existing pending Development migrations still follow the normal startup policy.
2. Customers: click the statement icon for a customer; confirm the account/name and current-year default. Filter inactive customers and check their saved history too. Without billing.read the icon is absent; customers.read alone must not expose statement API access.
3. Billing: select a customer in a historical year, then Actions > Customer statement. It must open that exact customer/year. No payment/edit/write action is offered inside the statement, and previous-year records remain unchanged.
4. Compare saved bills/opening/payment/correction/reversal entries and decimal signs against expected statement records for the selected billyear. Dates are separate; provider receipt text can differ from the posting year. Do not compare the statement sums to annual B/F as if an extra opening row had been inserted.
5. With over 15 entries, confirm More adds 15 at a time and totals remain full-year values. Change year/Refresh and check paging resets. Empty-year and request-error messages must be clear.
6. Print before loading every page. PDF preview/download/print must include the complete selected year, customer identity, company masthead, both totals, signed amounts and all dates/references. Statements over 5,000 entries must show the refusal instead of a partial PDF. Verify multipage headers/footer, long comments and decimal formatting manually.
7. Check X/Close/Escape, no backdrop dismissal, focus restoration, short/narrow/zoom internal scrolling and switching customers/years without stale results. Recheck current-year payment restrictions and customer grid ordering/grouping remain intact.

Next recommendation: after owner acceptance, consider bulk statement printing by estate as a separately chosen scope. Not started; no external messaging/sending added.