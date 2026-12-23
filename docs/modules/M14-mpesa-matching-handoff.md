# M14 M-Pesa receipt matching — ready for owner UI testing

## Latest owner clarification — current year and historical protection (21 December 2026)

Normal new-customer registration and payments continue in the current EAT year. Registration code is unchanged. There is no current-year membership freeze, snapshot table or migration 019. Annual rollover creates new rows only for active regular customers present in the immediately preceding annual list: 2027 uses 2026, without falling back to 2025 or creating a zero B/F for a missing member. Existing registration rows can still have missing bills completed; reruns remain idempotent.

Regular payments, M-Pesa matching, direct month edits and payment reversals are limited to the current business year. Entered posting/payment dates must also be current-year dates and cannot be future dates. Open-month selectors offer only this year, without older-year fallback. An older unmatched receipt can settle current-year carried debt; its original receipt date is preserved and shown separately from the posting date. Annual B/F already includes older debt recursively through the preceding year's closing balance.

Previous-year generation, opening-balance/charge corrections and reversals are refused by the API, including for Admin; UI actions are hidden or blocked. Historical lists/details/prints remain readable, and historical monthly views retain stored members even if the customer is now inactive. Current/next-year generation and current/future opening corrections retain their existing scope.

A read-only check found three KijaniWaste accounts with 2025 closing balances totalling 4,100 and no 2026 row. They are excluded from direct 2027 rollover; no automatic repair or live financial change was made. Earlier preview counts that included these accounts are historical.

Changes include BillingRules; SqlBillingStore generation/monthly/payment/edit/matching partials; SqlOpeningBalanceStore; current-year payment/month/edit/generation/opening dialogs; shared frontend business-time helper; AnnualCohortTests and CurrentYearPaymentTests. Test-only clocks verify Nairobi year rollover, recursive B/F and older receipt posting, rejection without financial effects, historical membership and normal existing registration coverage.

No new migration for this rule. Migration 018 belongs to the earlier matching implementation; its deployed state was not re-inspected. No deployed write, service restart, commit or push. Owner Development configuration remains preserved. Final follow-up verification: **168/168 backend checks passed**, 0 failed/skipped; isolated database count **0**. Solution build 0 warnings/errors; strict frontend type-check and development build passed (five existing font warnings). Logs: .artifacts/year-protection-final-full.log and .artifacts/year-protection-final-frontend.log. An earlier database-creation timeout passed on separate retry and in the clean final suite; no account/security code was changed for it. Owner UI retesting remains pending.


Owner selected this part after reporting M13 tested on 21 December 2026. M13 is accepted for progression; M14 has not been owner accepted.

## Delivered

### Owner follow-up — default filter, submenu and raw-message repair (21 December 2026)

- Payments opens with **Unmatched only checked**; clear it to show matched receipts too. M-Pesa now has **Payments** (/mpesa/payments) and **Raw messages** (/mpesa/messages) submenu screens, with no tabs. The Home card opens Payments; /mpesa redirects there. Existing guards, filters, pager, export and matching are retained.
- Read-only metadata found KijaniWaste uses datetime/nvarchar(max)/int for raw-message date/message/used; universal uses datetime2/varchar(max)/bigint. A fresh isolated variant reproduced HTTP 500: Dapper expected an Int32 Used constructor while the record expects nullable long. The SELECT now projects used as bigint and binds Unicode search text without ANSI loss. Neither deployed schema was changed. Both desktop raw-message forms/designers/models were compared again and are identical; primary remains the baseline.
- **Verification:** 15/15 focused M-Pesa/matching backend checks passed (int/null flags, Unicode search, existing bigint values above Int32, filtering/paging, permissions and matching). Solution build: 0 warnings/errors; strict TypeScript check and Angular development build passed with five existing font warnings. Internal database count: 0. Logs: .artifacts/m14-mpesa-fixes-tests.log and .artifacts/m14-mpesa-fixes-frontend.log. Earlier 158/158 full results below are historical; this repair used focused checks.
- **Files:** app.ts, app.routes.ts, home.component.ts, mpesa.component.ts, mpesa-payments.component.ts, SqlMpesaStore.cs and MpesaTests.cs. No new migration, deployed write, restart, commit or push. Migration 018 deployment state was not re-inspected; owner Development configuration was preserved.
- **Owner retest:** reload frontend and deliberately restart the updated Development API for the query fix. Check both submenu screens/highlights, no tabs, default Unmatched and clear-to-show-all, filters/More/Excel/matching, raw messages by day and text (including Unicode), and short/narrow/zoom layouts. M14 acceptance remains pending; next module not started.

M-Pesa > Payments now offers a customer icon on unmatched receipts to **Match and post billing payment**. The modal shows the original payer, phone, code and amount; suggests every exact saved M-Pesa-name/phone match; and reuses the searchable regular-customer picker. Suggestions never choose or write a customer automatically. The billing year is fixed to the current EAT year. Choose an open billed month and current-year posting date, then explicitly confirm posting.

The amount and code come from the locked receipt on the server. The entire amount goes into the chosen month (the accepted M13 lump-sum rule for all payment periods), into Mobile money income, and through the existing paidtoday/statement/later-year B/F/effect/audit writes. Matching also appends receipt-to-payment provenance and changes the desktop status to 1, in the same transaction. Success opens the existing payment details, effects and PDF receipt dialog. The list refreshes, removing the receipt when Unmatched only is enabled.

The M-Pesa code check now includes unreversed invoice receipts as well as regular/desktop payments. Invoice receipt posting takes the same tenant billing lock and shared check. This closes a reproduced case where concurrent matching and invoice payment both posted income for the same provider code. An incorrect payment must be reversed before reusing its code; invoice allocations and amount calculations are unchanged. Reasoned direct month corrections retain the accepted M13 semantics.

Reversal uses the existing billing.payments + billing.reverse authorization and reason. It adds opposite entries, changes the linked receipt back to unmatched and retains every payment/provenance/reversal record. Refresh the list before rematching. A stale dialog from before the earlier match/reversal is refused using the receipt's matching revision, even though its code/amount/status now look unchanged. A month edited after payment still prevents reversal under M13 rules; correct it through the existing month edit workflow.

## Source and deliberate adaptations

See M14-mpesa-matching-plan.md. The two read-only desktop copies are identical for the matching forms/designers, MpesaService, CustomerService and mpesa_details/MatchedMpesa models. Saved-name and contact comparisons are reused, with all candidates shown instead of the desktop's arbitrary first match. RegularPaymentPoster is reused for the already accepted web financial behavior.

The archived schema definitions for sp_FlagQuarterlyPay/sp_FlagSemiPay were reviewed read-only: the former omits the third-quarter opening-balance reduction; the latter writes firsthalf instead of firsthalfpay. Neither is executed or changed here. Matching uses the accepted M13 monthly lump sum rather than those legacy period branches. No historical data or financial calculations were rewritten.

This bounded part handles one explicitly confirmed receipt at a time. Bulk automatic posting, auto-clear month selection, external gateway lookup and automatic receipt messages are deferred. A receipt already present in desktop/web paidtoday is refused rather than silently linked or posted again. Existing M09 delete behavior remains; matched receipts cannot be deleted.

## API, migration and files

- GET /api/mpesa/payments/{id}/candidates and POST /api/mpesa/payments/{id}/match require **all three**: mpesa.read, billing.read and billing.payments. Trusted tenant Admin retains full access without grants.
- POST accepts account, year, month, date, expectedTransactionNumber, expectedAmount and expectedMatchRevision. The expected fields detect stale state and never override the source amount/code. Validation returns 400, absent/deleted source 404, and matched/changed/history-conflict source 409.
- Existing M-Pesa payment DTO adds matchRevision (0 before first web match, latest linked payment id afterwards). Existing regular-payment detail/receipt contracts remain intact.
- **018_mpesa_billing_matching.sql — tenant scope, pending on all deployed databases.** Applied only to fresh isolated test databases in this work. Adds mpesa_billing_payment with a payment FK, receipt lookup index and SELECT/INSERT grants; grants runtime UPDATE(status) only on mpesa_details. No master migration, account seed, historical backfill, table/column deletion or applied-script edit.
- Main backend files: SqlBillingStore.Mpesa.cs, shared transaction helper and reversal in SqlBillingStore.Payments.cs, matching revision in SqlMpesaStore.cs, MpesaReferenceGuard.cs and its call in SqlInvoiceStore.Receipts.cs, contracts/interface and Program.cs routes.
- Main frontend files: mpesa-match-dialog.component.ts, mpesa-payments.component.ts, mpesa.service.ts and api.ts. Shared picker/dialog/confirmation/receipt/PDF components are reused.
- Regression coverage: MpesaMatchingTests.cs, updated runtime-grant assertion in MpesaTests.cs, isolated fixture migration list, and unique default synthetic M-Pesa codes in ReceiptTests.cs. M09 fixture dates now use non-overlapping intervals after a full run exposed a random date collision (+99 from another fixture), without changing date-filter expectations.

Production and Worker startup DDL remain disabled. The next deliberately started Development API applies pending numbered migrations using the existing checksummed runner. No running service was restarted here. The owner's uncommitted appsettings.Development.json was preserved. Recovery retains the new table and all history; correct/reverse through audited workflows, never delete financial rows.

## Internal verification

The original seven new matching checks failed before implementation (confirmed missing route 404). The first full backend suite passed 156/156 including simulated late-write failure rollback, duplicate/concurrent refusal, validation rollback, permission combinations, tenant separation and reversal/rematch. A subsequent stale-history check reproduced an unwanted 201 after reversal before adding the matching revision guard. Final verification results are recorded in PROGRESS.md.

Two further tests reproduced shared-code failures before the integrity fix: an invoice receipt could be matched again, and concurrent invoice/matching requests both returned 201. The shared guard now covers both posting orders and reversal release; final results are in PROGRESS.md.

Final: **158/158 backend tests passed, 0 failed/skipped**, SQL Server 12.0.2000.8. Focused matching/invoice/regular-payment suite: **28/28**. Full solution build: **0 warnings/errors**. Strict TypeScript check and Angular development build passed; five existing Google Fonts @import warnings remain. Final isolated database count: **0**, including guarded cleanup of one idle exact internal fixture found by the post-run metadata check. Final log: .artifacts/m14-final-158-tests.log. No owner M14 UI result is implied.

No browser/UI suite, deployed financial write, service restart, commit or push was performed. Builds are separate from running application outputs. Known Google Fonts nested @import warnings predate this change.

## Owner manual checklist

Use a tenant whose database you have confirmed is disposable test data; do not assume a company code still maps to its earlier database. Start the updated Development API deliberately and confirm migration 018 applies before testing. Existing pending 016/017, if any, apply in that same startup. Reload the frontend.

1. Open M-Pesa > Payments. Date/search/Unmatched only/More/Excel still work. On an unmatched receipt choose the customer icon; check the unchanged original code/amount/payer/phone.
2. Check saved M-Pesa-name and phone suggestions, including multiple possible matches. None is selected automatically. Search manually when no suggestion exists. Select a customer and verify estate, house and account.
3. Only current-year billed months with nothing paid are available; the year is fixed. The month is not selected automatically. A customer without open months gets a clear explanation. Fractional, zero or missing source amounts cannot be posted; future dates are refused.
4. Choose an open month and a valid date. Decline confirmation, then cancel the dialog: no payment, income or matched status is written. Outside clicks do not close the modal. X/Escape follow the same discard confirmation as Cancel.
5. Confirm one receipt. Read **What was updated**, print its receipt and check Billing > Payments, customer payment history and Accounts > Income/Money accounts. One Mobile money income and one regular payment carry the source transaction code. A lump sum stays in the selected month and covers later months through the running balance.
6. Pay into the current year with next year already generated: confirm next-year B/F decreases by the payment amount. Confirm previous-year matching/payment/reversal attempts are refused without effects. Compare the same customer's monthly balance and statement with desktop-compatible expected figures. Do not run desktop and web matching concurrently for the same receipt.
7. Refresh: the receipt is Matched; it disappears under Unmatched only. A duplicate match from another stale dialog is refused. A source transaction already posted through the desktop/manual web entry is refused without changing status or posting income.
   Also try a code already used by an unreversed invoice receipt: matching must refuse it; after matching, an invoice payment using that code must also be refused. Reverse the incorrect original posting before correcting the allocation.
8. Reverse the new payment with a reason. Check negative income, statement/payment history, restored later-year B/F and unmatched receipt status. Refresh and match to the corrected customer/month; both payment histories remain. A dialog opened before match/reversal must refresh before posting again.
9. A user missing any of mpesa.read/billing.read/billing.payments cannot match; Admin can without individual grants. A billing manager without billing.reverse cannot reverse. Check tenant switching/stale tabs retain the existing fail-closed session behavior.
10. Check short/narrow/zoomed layouts, internal scrolling, reachable footer actions, nested confirmations, loading/errors and keyboard focus. No document scrolling or outside dismissal. Record any issue before the next module.

Next recommendation after M14 acceptance: choose printable customer statements by year from the handoff sequence. It has not been started.

Owner retest for this follow-up: deliberately load the updated Development API/frontend, then use a confirmed disposable tenant. Register a customer and confirm normal current-year billing. Pay/match/edit a current-year open month; match an older receipt and compare original receipt date with posting date. View previous-year lists, including an inactive stored member, and confirm payment/edit/reversal/opening/charges/generation are unavailable or refused. Preview next-year rollover: only eligible preceding-year members appear, missing prior-year accounts are excluded, and rerunning only fills legitimate gaps. Verify next-year B/F adjusts after a current-year payment/reversal. No acceptance result is recorded yet.