# Latest: M34 Excel import of estates and customers (new company onboarding) — ready for owner UI testing (29 December 2026)

**Screens:** Estates and Customers each have **Import from Excel** (estates.write / customers.write): Download template → choose the filled .xlsx → **Check file** lists every problem as Row, Column, Problem → **Save N rows** only after a check with no problems. Import estates first; customers name their estate by code or name.

**Rules:** every row runs the same create code as New estate / New customer (unique tel and ID numbers, 07 form, numbering, house code, system account no., opening balance line, balance row, first payment year, pickup day), inside one transaction with a savepoint per row, so duplicates inside the file are caught too. Check always rolls back; save writes the whole file or nothing. Blank cells take the form defaults (today, estate charges, Monthly, default first payment month/year, SMS Yes, WhatsApp No). Type: Cash or Credit ("Invoice" = Credit). Status always Active. Create only; .xlsx only, max 5 MB and 5,000 rows.

**Template:** Customers sheet with text-formatted Tel/ID columns, drop-downs (Type, Estate codes, Payment period, First payment month, Pickup day) from a hidden Lists sheet, and an Instructions sheet. Estates sheet: Code, Name, Start no, Charges.

**Endpoints:** `GET /api/imports/{estates|customers}/template`, `POST /api/imports/{estates|customers}/check` and `/save` with `{ fileName, content(base64) }`. New server library: ClosedXML. No migration.

**Verification:** full backend suite **458/458 passed** (11 import tests); leftover test databases dropped. Strict TypeScript and Angular development build passed. Headless browser check with a stubbed API only. No owner acceptance claimed.

**Design / plan:** docs/superpowers/specs/2026-12-29-excel-import-design.md, docs/superpowers/plans/2026-12-29-excel-import.md.

# Previous: M33 First payment year, new customers not excluded, and pickup day — ready for owner UI testing (29 December 2026)

**First payment year:** the New customer form shows a **Year** next to First payment month (this year or next) and "Billing starts <Month YYYY>". Default: next year when the month is before the account date's month (registered December, first payment January → January next year). A first payment next year creates only next year's balance row, billing from that month (nothing prepaid, no row for this year). This year is unchanged (desktop prepaid months). The server applies the same default when the year is left out and refuses other years (400). Note: the rule covers any earlier month, so a June registration with an April first payment also defaults to next April unless this year is picked.

**New customers and the exclude box:** "No payment 12 months" is flagged only for customers whose account date is at least 12 months before today (EAT).

**Pickup day:** optional Monday–Saturday on the customer form (create and edit, "Not set" allowed). Customers list: a sortable **Pickup day** column (week order, not set last) and a filter (All days, Monday…Saturday, Not set).

**Migration:** `database/universal/031_customer_pickup_day.sql` (additive: dbo.customer.PickupDay, nullable, CHECK Monday–Saturday). Applied by the Development API at its next start.

**Verification:** full backend suite **447/447 passed**; leftover test databases dropped. Strict TypeScript and Angular development build passed. Headless browser check with a stubbed API only (year default, Billing starts note, pickup day column and filter). No owner acceptance claimed.

**Design / plan:** docs/superpowers/specs/2026-12-29-first-payment-year-and-pickup-day-design.md, docs/superpowers/plans/2026-12-29-first-payment-year-and-pickup-day.md.

# Earlier: M32 Generate a year can leave out customers who stopped paying, and Reactivate brings them back — ready for owner UI testing (28 December 2026)

**Exclude box (Billing › Generate a year):** "Exclude customers with no payment in 12 months who owe (they become InActive)", off by default. A customer is excluded when the run would create their new row, their new B/F is above zero and their net `Payment` statement lines in the 12 months up to today (EAT) are zero or less (a reversed payment does not count). Customers in credit and existing rows with missing bills are never excluded. The new flag **No payment 12 months** is always shown and filterable; with the box ticked the totals leave those customers out and show "To be made inactive: N". Generate sets them InActive (no row, no bills) and records them on the run.

**Reactivate:** the run details list "Made inactive (N)" with a Reactivate button per customer, and InActive rows on the Customers list have one too. `POST /api/customers/{id}/reactivate` (customers.write) sets the customer Active and, for every billed year from the current business year on (oldest first), adds the row and bills Generate would give them; 409 when already active. The run line shows when and by whom.

**Migration:** `database/universal/030_billing_run_inactive.sql` (additive: dbo.billing_run_inactive). Applied by the Development API at its next start.

**Design / plan:** docs/superpowers/specs/2026-12-28-year-exclude-unpaid-design.md, docs/superpowers/plans/2026-12-28-year-exclude-unpaid.md.

# Earlier: M31 SMS bulk sending, delivery status and the client quick edit — ready for owner UI testing (28 December 2026)

**Bulk:** reminder lists (hand-sent and monthly automatic) with **more than 10** messages waiting go out through the provider's `sendbulk` (up to 1000 per request), each recipient still re-checked and claimed before the call, never resent. 10 or fewer keep the single send. Accepted messages keep the provider's message id.

**Delivery:** the background sender asks `getdlr` for accepted messages 2 min after sending, then 10 min, 30 min, 2 h, 6 h, 12 h, until a final result or 26 h (max 200 checks per company per pass). The **Last send list** shows a Delivery column (Delivered, Waiting, Number not active, Cannot deliver, Blocked our sender, Sent to network) and refreshes every minute while checks continue.

**Client quick edit (SMS reminders):** pencil on each client row; `PUT /api/customers/{id}/contact` changes only name, tel and a missing required ID number, and checks only those. Status column hidden in the client list.

**Migration:** `database/universal/029_sms_delivery.sql` (additive: messageid, delivery, deliverytime, dlrcheckedutc, dlrchecks on dbo.sms_reminder_item). Applied by the Development API at its next start.

**Design / plan:** docs/superpowers/specs/2026-12-28-sms-bulk-and-delivery-design.md, docs/superpowers/plans/2026-12-28-sms-bulk-and-delivery.md.

# Earlier: M30 Companies (tenant provisioning) and SMS balance — ready for owner UI testing (27 December 2026)

Peter (the superadmin, after his first password change) gets Settings › **Companies (all)**: list companies and create one. The server creates the database from a script (database/baseline/000_desktop_schema.sql, the desktop schema taken from KijaniWaste), applies every tenant migration, adds the company details and switches the company on. A failed setup shows the step and the error and can be retried. Other users get 404 from /api/platform. The top bar also shows the **SMS balance** (desktop getbalance call) for users who can read messages; click it to refresh. The top menu folds into its Menu button when it does not fit.

**Configuration:** new connection strings `TenantTemplate` (server only, no database) and `Provisioning` (a login that may CREATE DATABASE). Without `Provisioning`, Create says it is not available. No migration for existing companies.

**Verification:** full backend suite **414/414 passed** before the SMS balance commit; after it, the SMS, endpoint and access tests passed (6 + 19). Leftover test databases dropped. Strict TypeScript and Angular development build passed. Headless browser checks with a stubbed API only. No owner acceptance claimed.

**Handoff:** docs/modules/M30-tenant-provisioning-handoff.md.

# Earlier: M29 receipt switches, idle sign-out, sign-in company code — ready for owner UI testing (27 December 2026)

Two receipt switches in Company settings: *automatic matches* (existing SendPaymentReceipt) and *matching by hand* (new ManualMatchReceipt); either needs the PAYMENT RECEIPT SMS template. Manual match and Match several now say where receipts are going or why not. Idle sign-out after 5 minutes (30-second warning; username kept, cursor in password). The company code is remembered and locked on the sign-in screen (✕ clears after a confirm). The top bar shows the company's own name. The Syncfusion Google Fonts build warning is removed.

**Migration:** tenant **028_manual_match_receipts.sql** (company_details.ManualMatchReceipt, copied from SendPaymentReceipt); applied by the Development API at its next start (owner approved, includes KijaniWaste).

**Verification:** full backend suite **400/400 passed**; leftover test databases dropped. Strict TypeScript and Angular development build passed. Headless browser checks with a stubbed API only. No owner acceptance claimed.

**Handoff:** docs/modules/M29-receipt-switches-idle-signin-handoff.md.

# Previous: M28 Match several and phone numbers — ready for owner UI testing (26 December 2026)

Customer numbers are saved as 10 digits starting with 0 (254/+254 and a missing leading 0 are converted on save) and are unique across customers in that form; an unchanged old number is kept on edit. **Customers › Phone numbers to fix** lists shared, entered-twice and not-in-07-form numbers; admins can **Convert to 07 form**. **M-Pesa › Payments › Match several** proposes one customer per unmatched payment (M24 rules, SMS and API, auto matching on or off), lets the user tick, and posts each payment separately to the first unpaid month or a chosen month, with receipts and audit.

**Migration:** none.

**Verification:** full backend suite **389/389 passed** (RulesTests +3, CustomerTests +5, PhoneIssueTests 4, BulkMatchTests 8); leftover test databases dropped. Strict TypeScript and Angular development build passed. Headless browser checks with a stubbed API only. No owner acceptance claimed.

**Handoff:** docs/modules/M28-bulk-matching-phone-numbers-handoff.md.

# Previous: M26 addition — simulator Development only and Save for real (26 December 2026)

The automation simulator now exists only in Development (`Simulator:Enabled`, forced off in Production; endpoints unmapped, menu hidden, screen notice elsewhere). Simulated payments can act as truly paid: **Random scenarios › Save for real** saves the 5 cases as real `SIM…` inbox payments in any Development company (KijaniWaste included, owner ruling) using the company's own Paybill / Buy Goods and settings, with a live status table (stage, posted account/month, SMS, last log). **Every SMS for a simulated payment goes to the "Send SMS to" number entered** (required, also on Real test run). **Undo simulated payments** reverses and deletes them. Run reminders now stays on the `Simulator:RealRunDatabases` allowlist.

**Migration:** tenant **027_simulated_payments.sql** (dbo.simulated_payment); applied to the Development tenants on the 26 December restart.

**Verification:** full backend suite **357/357 passed** (4 new real-save tests, rewritten real-run tests); leftover test databases dropped. Strict TypeScript and Angular development build passed. Headless browser check with a stubbed API only. No owner acceptance claimed.

**Handoff:** docs/modules/M26-automation-simulator-handoff.md (Save for real).

# Previous: M26 addition — simulator random scenarios (26 December 2026)

Settings › Automation simulator opens on **Random scenarios**: choose Paybill or Buy Goods and press **Run 5 random**. Random active customers billed this year get one rehearsed payment each — Exact (what they owe), More (+500), Less (half), Another way (Paybill phone only / Buy Goods phone with an unknown name) and No match (unknown account and phone). Each runs through the existing rolled-back preview; nothing saved or sent. Table per payment (matched and why, month, owed before → after, SMS); click a row for the steps. **Also:** migration 023 restored to its applied text and its later changes moved to new tenant migration **026_payment_intake_retry.sql** (payment_inbox.nextattemptutc, Equity DELETE grant); 024–026 applied to the Development tenants on the 26 December restart.

**Verification:** full backend suite **353/353 passed** (5 new scenario tests, 1 migration test); leftover test databases dropped. Strict TypeScript and Angular development build passed. Headless Edge check with a stubbed API only. No owner acceptance claimed.

**Handoff:** docs/modules/M26-automation-simulator-handoff.md (Random scenarios).

# Previous: M27 Profit & Loss — ready for owner UI testing (25 December 2026)

Read-only **Accounts › Profit & Loss** (and a Home Reports card) for any dates up to one year, default this month to today (EAT). **Income** = money received: Regular payments (net of reversals and payment corrections) and Invoice payments (net of reversals) — the same total as Accounts › Income. **Expenses** = every expense dated in the range (paid or pay-later bill) by expense type ("No type" for untyped). **Profit** = income − expenses; a negative result shows as **Loss** in red. Print (PDF with company header) and Excel. Visible to users with both accounts.read and expenses.read (Admin always); the print header endpoint also opens to them. The desktop sp_PnL is not used (its profit was always 0). **Income screen fix:** payment corrections (CustomerPaymentEdit) now count as income, Source "Payment correction".

**Migration:** none.

**Verification:** full backend suite **347/347 passed** (5 new tests); leftover isolated test databases dropped. Strict TypeScript and Angular development build passed. Headless Edge check with a stubbed API only. No owner acceptance claimed.

**Handoff:** docs/modules/M27-profit-loss-handoff.md.

# Previous: M26 Automation simulator — ready for owner UI testing (25 December 2026)

Admin-only **Settings › Automation simulator**. **Payment** tab: enter a made-up M-Pesa payment (Paybill or Buy Goods, amount, phone, payer name, account typed; or fill from a customer) and see what the automatic jobs would do — received, matched (to whom and why, or why not, with candidates), posted (month, owed before/after), acknowledgement (receipt or thank-you text and number) and the exact log lines. It runs the real intake and matching code in a transaction that is always rolled back: nothing is saved or sent. "As if auto matching / receipts were on" and the other mode apply inside the preview only. **Pull now** fetches M-Pesa payments at once. **Reminders** tab: who this month's automatic reminder would go to, with text and grouped skip reasons; nothing written. **Real test run** tab (only when `Simulator:RealRun` is on — default in Development, never in Production — and the company's database is listed in `Simulator:RealRunDatabases`, empty by default): a SIM… test payment through the real path with a real receipt SMS, and Run reminders now (once a month, respects on/off); both audited. Do not list live companies: the Development API is connected to live KijaniWaste.

**Migration:** none.

**Verification:** full backend suite **342/342 passed** (17 new tests, including the final review fixes); leftover isolated test databases dropped. Strict TypeScript and Angular development build passed. Headless Edge check with a stubbed API only. No owner acceptance claimed.

**Handoff:** docs/modules/M26-automation-simulator-handoff.md.

# Previous: M25 Monthly balance reminders — ready for owner UI testing (25 December 2026)

Part E of the M-Pesa automation design. Settings › Company settings › **Monthly reminders** (off by default): day of the month 1–28, time (EAT, default 09:00) and the SMS template. Only companies that switch it on are touched. A new background scheduler checks every company every 5 minutes; on the set day at or after the set time it queues the balance reminder for every active customer who owes (SMS allowed, valid unshared mobile, current-year billing), once per company per month, and the existing SMS reminder sender sends it in the background through the SMS API. Balances are re-checked just before each send; a missed day catches up the same month only; turning it on or moving the day never sends a backlog; switching it off stops the rest of a list still sending; a blocked run (no SMS API, mobile-app gateway, template gone) retries once a day. Every recipient and a monthly summary are in the automation log (kind Reminders); the card shows the last and next run.

**Migration:** tenant **025_monthly_reminders.sql** (company_details Reminder* settings; sms_reminder_batch.automatic; dbo.monthly_reminder_run). Pending on deployed databases; it applies on the next Development API restart. Apply it before deploying this build elsewhere.

**Verification:** full backend suite **325/325 passed** (20 new tests, including the final review fixes); leftover isolated test databases 0. Strict TypeScript and Angular development build passed. Headless Edge check with a stubbed API only. No owner acceptance claimed.

**Handoff:** docs/modules/M25-monthly-reminders-handoff.md.

# Previous: M24 Auto-matching and payment receipts — ready for owner UI testing (25 December 2026)

Part 3 of the M-Pesa automation design. Settings › Payment links › **Match received payments automatically** (off by default): API payments (callback, pull, Equity, Family; never pasted SMS) are posted when exactly one customer matches — Paybill by system account number, then ID number, then phone; Buy Goods by saved M-Pesa name or phone — to the first unpaid billed month of this year (desktop auto clear), username `auto`. Otherwise they stay for manual matching with the reason in the automation log (kind Matching). With "Send payment receipt" on, every M-Pesa match (automatic and manual) queues one SMS from the **PAYMENT RECEIPT** template (new `<Code>` token; `<Bal>` = balance after the payment); unmatched Buy Goods payers get a thank-you from an optional **PAYMENT RECEIVED** template. Receipts go out in the background through the SMS API, once each, logged (kind Receipts).

**Migration:** tenant **024_auto_matching_receipts.sql** (company_details.AutoMatch; payment_inbox matchstate/matchedutc/mpesaid; dbo.payment_receipt_queue). Pending on deployed databases; it applies on the next Development API restart.

**Verification:** full backend suite **305/305 passed** (21 new tests, including the final review fixes); leftover isolated test databases were dropped. Strict TypeScript and Angular development build passed. Headless Edge check with a stubbed API only. No owner acceptance claimed.

**Handoff:** docs/modules/M24-auto-matching-receipts-handoff.md.

# Previous: M23 Dashboard — ready for owner UI testing (24 December 2026)

Admin-only **Dashboard** next to Home (Home stays the first page), in the top bar navy. Month and estate filters; tiles for active customers, collected vs billed, outstanding (the Who owes figure) and M-Pesa today with unmatched; billed vs collected by month; a Needs attention list (unmatched M-Pesa today, customers with charges 0, estates with no default charges, users who must change their password — never the protected peter — and a missing SMS key), each opening its screen; collections by estate with rate bars (amber below 85%), totals and Excel. Ordinary users see no menu item and get 403 from the API. Read-only: no migration.

**Verification:** full backend suite **284/284 passed** (5 new tests), leftover test databases 0. Strict TypeScript and Angular development build passed. Headless Edge check with a stubbed API only. No owner acceptance claimed.

**Handoff:** docs/modules/M23-dashboard-handoff.md.

# Previous: M22 Payment intake (M-Pesa callback and pull, Family Bank, Equity Bank) — ready for owner testing (24 December 2026)

Part 2 of the M-Pesa automation design. Safaricom C2B, Family Bank and Equity Bank post payments to one secret link per company (`/api/pay/<code>/<secret>/…`; only a hash is stored, the link is shown once). Payments go through a new inbox into `mpesa_details` (FromApi, Ho, BillRefNumber), once per transaction number, by a background worker; an optional 5-minute Safaricom pull catches missed callbacks. Settings › **Payment links** sets Paybill/Buy Goods, till, pull and the Equity login, and generates the links. M-Pesa › Payments shows **Account typed** and **Source** (API/SMS), also in Excel. Every payment and pull run is written to the automation log (kinds intake/pull). No new permission: settings.read/write.

**Verification:** full backend suite **279/279 passed** (46 new tests, including the final review fixes); one leftover isolated test database was dropped. Strict TypeScript and Angular development build passed. Headless Edge check with a stubbed API only. No owner acceptance claimed.

**Migration:** tenant **023_payment_intake.sql** (mpesa_details Ho/FromApi/ProcessingDate/BillRefNumber where missing; tblMpesaApiAuth IsPaybill/TillNumber/PullEnabled; company_details.PaymentLinkHash; dbo.equity_api_auth; dbo.payment_inbox). Pending on deployed databases; it applies on the next Development API restart. Callbacks need the app on a public HTTPS address.

**Handoff:** docs/modules/M22-payment-intake-handoff.md.

# Previous: M21 Customer numbers, account-number SMS and automation log — ready for owner UI testing (24 December 2026)

Part 1 of the M-Pesa automation design (sections A, F, G). Customers get an optional, unique **ID number** and a **system account number**: the company letter plus a running number (K1, K2…), never reused. Settings › Customer numbers sets the letter, which locks once numbers are issued, and the Require ID number option; it also numbers existing customers, oldest first. New customers are numbered on save. The customer dialog has **Send by SMS**, which uses the `ACCOUNT NUMBER` template and the new `<SysAcc>`/`<Paybill>` tags; bulk sending goes through SMS debt reminders. Settings › **Automation log** lists every automatic action (done / skipped / failed) with filters and Excel export. No new permission: settings.read/write and messages.send.

**Verification:** full backend suite **233/233 passed**, leftover test databases 0. That is 21 new tests, including three number assignments run at the same moment. Strict TypeScript and Angular development build passed. Headless Edge check with a stubbed API only. No owner acceptance claimed.

**Migration:** tenant **022_customer_numbers_automation_log.sql** (customer IdNo/SystemAccountNo with unique filtered indexes, company_details AccountPrefix/RequireIdNo, counter SysAccount, dbo.automation_log). Pending on deployed databases; it applies on the next Development API restart.

**Handoff:** docs/modules/M21-customer-numbers-automation-log-handoff.md.

# Previous: M20 Collections by date — ready for owner UI/PDF/Excel testing (24 December 2026)

Ports desktop PaidByDate / ReportPaidByDate (identical in both desktop sources). Menu: Customers › Billing › Collections by date; Home card; permission billing.read. Reads dbo.paidtoday by entry date with From/To, estate, mode and search filters, summary by mode, a By-day list (click to show one day), paged grid, and Print (day sub-totals + grand total) / Excel (Collections + By day sheets) of the complete filtered report (refused over 20,000 rows).

Differences from desktop: rows whose account no longer exists are shown as "Unknown customer" instead of being dropped (KijaniWaste: 250 rows, KES 106,650); reversal rows appear negative; payment mode is normalised (MPESA/Mpesa → MPESA, blank → Not recorded). This is not Billing › Payments, which lists web regular_payment entries.

**Verification:** full backend suite **212/212 passed**, leftover test databases 0; CollectionsTests 4/4; strict TypeScript and Angular development build passed; headless Edge check with a stubbed API only (screen, by-day click, print preview, Excel download). No owner acceptance claimed.

**Migration:** none.

**Handoff:** docs/modules/M20-collections-by-date-handoff.md.

# Previous: M19.2 background SMS sending and last send list (24 December 2026)

Owner requested: queue sends in the background, a status table for the list the user can review afterwards, overwrite the list on the next send, and Select all excluding ineligible clients. Also in this checkpoint: excluded numbers hidden, <Bal> messages limited to clients with a balance, header All checkbox, Export to Excel of the table rows.

Sending now runs on the API server (SmsReminderDispatcher hosted service, woken on create, polls every 15 s; disabled in Testing). Closing the browser does not stop it. The screen has a Last send list tab with per-recipient status, refresh (auto every 3 s while pending) and Stop (pending become Skipped). Each user's new send replaces only their own previous finished/expired list; a new send is refused (409) while their list still has pending items. Lists now expire at the end of the business day (EAT midnight) instead of 30 minutes. Select all ticks only SMS-allowed clients with a Safaricom number.

**Verification:** full backend suite **208/208 passed**, leftover test databases 0; reminder tests 26/26; strict TypeScript and Angular development build passed. Fake gateway only. No browser check or owner acceptance claimed.

**Migration:** tenant **021_sms_reminder_replace.sql** (procedure dbo.sms_reminder_replace, EXECUTE granted to app_runtime), pending on deployed databases; applies on the next Development API restart.

**Handoff:** docs/modules/M19.1-messaging-workspace-handoff.md (M19.2 section).

# Previous: M19.1 messaging workspace — ready for owner UI testing (23 December 2026)

Owner requested options/message preview left and clients right, complete location/system list without client pagination, SMS/WhatsApp eligibility and custom messages without a template. Owner clarified actual sending remains SMS only. Implemented complete canonical customer reads with all statuses/balances/missing-billing cases, estate/road/status/period/search/balance/channel filters, separate saved consent flags and selection helpers. Default chosen template/text preview appears left; clicking/checking a client loads their authoritative personalized preview. Custom text is literal and requires no saved template or annual row. Debt/Paid templates retain current-year financial requirements; missing figures are not invented. Previous-year protection is unchanged.

Preserved explicit bulk review/confirmation, tenant permissions/CSRF/Admin, durable immutable snapshots and claims, stale-source checks, stop-after-current, no automatic retries and factual API acceptance/unconfirmed statuses. Explicit batches allow up to 5,000 recipients without capping/truncating the complete client list; compact send results avoid retransferring the whole batch each time. WhatsApp flags do not claim delivery and no WhatsApp sending was added.

**Verification:** final focused backend **40/40 passed**, no failures/skips; solution build **0 warnings/errors**; strict TypeScript and Angular development build passed (five existing font warnings). Includes 2,101-recipient XML selection, literal custom/no-template/no-billing, general vs financial templates, complete location reads, compact responses, new snapshot permissions and tenant isolation, plus prior SMS/template/billing/migration/security regressions. Fake gateway only. Final internal database count **0**. No UI/browser suite or owner acceptance claimed. Logs .artifacts/m19-1-final-tests.log, m19-1-solution.log, m19-1-typecheck.log, m19-1-frontend.log, m19-1-cleanup.log.

**Migration:** tenant **020_messaging_customers_custom_text.sql**, pending on deployed databases; applied only in deleted isolated fixtures. Adds custom/customer selection snapshots and widens row/balance nullability for genuinely unbilled customers; replaces only the row uniqueness constraint with filtered row/customer indexes, preserving history. No table/column drop, business backfill, master migration or applied-script edit. 019 preserved; deployed019/018 state not inspected. No live SMS, deployed business write, service restart, commit or push. Owner Development config/prior work preserved.

**Handoff:** docs/modules/M19.1-messaging-workspace-handoff.md; source/scope: docs/modules/M19.1-messaging-workspace-plan.md. Owner UI testing is the current gate. Collections by date remains next and unstarted. Earlier checkpoints/limitations are historical where superseded.

# Latest: M19 SMS debt reminders — ready for owner UI testing (23 December 2026)

Owner said next after M18's toolbar adjustments, continuing the authorized remaining modules one by one. Delivered Messages > SMS debt reminders and Home card: current-year Who owes recipient selection, estate/period/search, saved-template paging, up to 100 explicitly selected recipients, exact personalized preview, consent/contact/duplicate/length blocks, shared confirmation, saved outcomes/history and stop/confirmed continuation of Pending only. Configured SMS API only; mobile-app gateway mode is explicitly blocked because its desktop global profiles have no tenant boundary. WhatsApp/ApiWap/custom sends/scheduling remain outside this part.

Before every attempt, the server revalidates current source values and durably claims the item before HTTP. Replays/concurrency cannot attempt the same item twice. Accepted is API acceptance, never delivery. Unknown/Dispatching are unconfirmed and never automatically resent. Preview/cancel writes nothing. Tenant Admin has full within-tenant access; normal users see their own batches. Uses the approved MonthlyCte balance for all periods and existing saved templates/SMS settings/protocol; no financial formula changes.

**Verification:** final focused backend **33/33 passed**, no failures/skips; solution build 0 warnings/errors; strict TypeScript and Angular development build passed (five existing font warnings). Fake gateway only; no browser/UI suite or owner acceptance claimed. Final internal database count **0**. Logs: .artifacts/m19-final-tests.log, m19-build.log, m19-typecheck.log, m19-frontend.log, m19-cleanup.log.

**Migration:** 019_sms_reminders.sql, tenant snapshot/outcome journals and least-privilege grants, **pending on deployed databases**; applied only in deleted isolated fixtures. No master migration/applied-script edit, live SMS, deployed business write, restart, commit or push. Owner Development config and earlier uncommitted work preserved; 018 deployed state not re-inspected.

**Handoff:** docs/modules/M19-sms-reminders-handoff.md; source/scope: docs/modules/M19-sms-reminders-plan.md. Owner UI testing is the current gate. Collections by date is next after this gate, not started. Earlier Latest/current/next notes below are historical where superseded.

# Latest: M18 Who owes reports — ready for owner UI/PDF/Excel testing (23 December 2026)

Owner follow-up: the Group by estate control now expands into the freed toolbar space, with a wider minimum and a single-line label; the checkbox stays a compact square. Grouping behavior is unchanged. Frontend build passed (five existing font warnings); log .artifacts/m18-group-width.log.

Owner UI follow-up (23 December 2026): Who owes search now uses half its previous flexible width and half its former minimum width; filtering behavior is unchanged. Frontend development build passed (five existing font warnings), log .artifacts/m18-search-width.log. Visual acceptance remains with the owner.

Owner authorized Who owes, bulk SMS reminders and collections-by-date one by one. Owner accepted the recommended current-billing source after the separate legacy totals were explained. Delivered Customers > Billing > Who owes/Home card: current-year Owing default, monthly/quarterly/half-yearly/yearly period filters, estate/search, clear-credit/all, server sorting, Estate-only grouping, 15-row More, full-scope owing/credit/net/paid totals, statement drilldown and complete PDF/Excel. Reuses the accepted MonthlyCte balance; no legacy period-table calculations or history repair. Previous years remain read-only.

**Verification:** 24/24 focused backend checks passed (Who owes 5 + existing Billing/BillingMonth 19); solution build 0 warnings/errors; frontend strict type-check/development build passed (five existing font warnings). Offline actual-writer workbook checks passed for debt rows/identifiers/signed numeric totals/literal text/completeness and prior statement export regressions. Final internal database count 0. No new migration/019, deployed financial write, restart, commit or push; previous 018 deployment state not inspected and owner config/prior work preserved. No UI/PDF/Excel visual acceptance claimed.

**Handoff:** docs/modules/M18-who-owes-handoff.md; source/scope: docs/modules/M18-who-owes-plan.md. Load updated API/frontend deliberately and owner-test the first remaining module. Bulk SMS reminders is authorized next after this UI gate, then collections by date; both remain queued/not started. No external messages sent. Earlier checkpoints below are historical where superseded.
# Latest: M17 statement entry export to Excel — owner UI/Excel testing pending (22 December 2026)

Owner instructed next part after M16, authorizing its recommended statement export without individual prior UI acceptance outcomes supplied. Added Export to Excel to individual Customer statements and Estate statements. Complete existing all=true reads feed Summary/Entries XLSX sheets with authoritative saved totals, signed numeric amounts, literal identifiers/raw dates, filters and frozen headers. Reuses primary desktop AllPages/XLSX helper semantics; relevant primary/-lic copies matched. No financial/schema/API changes.

**Verification:** strict frontend TypeScript and Angular development build passed (five existing font warnings); offline production-mapper/actual-writer XLSX XML verification passed for complete rows/totals/types/literal formula-like text/freeze/filter behavior and partial/unsafe-value refusal. Synthetic artifact .artifacts/m17-workbook-check.xlsx; reproducible tool tools/Verify-StatementExcel.cjs. No browser/Excel UI testing performed. No backend build/SQL suite needed or rerun; previous 8/8 API results are historical. No migration/live write/restart/commit/push; owner Development config/prior work preserved. Explicit dependency declaration reuses installed Syncfusion 36.1.28 without upgrading.

**Handoff:** docs/modules/M17-statement-excel-handoff.md; plan/source: docs/modules/M17-statement-excel-plan.md. Stop for owner UI/Excel/PDF regression checks. Next recommendation after acceptance: legacy Who owes yearly/half-yearly/quarterly pending and balance reports; not started. Older current/next checkpoints below are historical where superseded.
# Latest: M16 bulk yearly statements by estate — owner UI/PDF testing pending (22 December 2026)

Owner instructed continue next part after M15, authorizing the recommended estate statement batch without supplying individual UI/PDF acceptance results. Delivered Customers > Billing > Estate statements and Home card, required estate/year filters, 15-row customer summary paging, full-estate saved-entry totals, individual statement drilldown and one complete PDF with each customer on a new page. Uses current estate assignments, all statuses with saved entries, signed amounts and existing M15 statement/date semantics. No artificial B/F or history repair.

**Verification:** M15/M16 focused backend checks **8/8 passed**, final internal database count **0**. Solution build 0 warnings/errors; strict frontend TypeScript check/development build passed (five existing font warnings). Batch printing refuses over 500 customers or 5000 entries rather than truncating. New read route uses existing billing.read and one consistent tenant-bound read; no new migration, deployed write, service restart, commit or push. Migration018 deployed state not re-inspected; owner Development config/prior work preserved.

**Handoff:** docs/modules/M16-estate-statements-handoff.md; source/scope: docs/modules/M16-estate-statements-plan.md. Stop for owner UI/PDF retesting, including multi-customer/multipage PDF identity and legacy single table reports sharing the renderer. No browser suite or PDF visual acceptance was performed. Next recommendation after acceptance: separately scoped statement entry export to Excel; not started. Earlier M15/current checkpoints below are historical where superseded.
# Latest: M15 customer statements by year — owner UI/PDF testing pending (22 December 2026)

Owner said next after Customers Syncfusion and then continue, authorizing the previously recommended statement module without individual UI checklist results supplied. Added shared read-only statement modal from Customers row icon and Billing month-by-month Actions, historical year selection, 15-row More paging, full-year saved debit/paid totals and complete-year PDF preview/print. Reuses primary desktop StatementView/ReportCustomerStatement/canonical customer_statement; six relevant files matched -lic hashes. Provider receipt dates are shown separately from posting/entry dates, with one result per saved statement row. No annual B/F or historical repair is manufactured; signed corrections are preserved.

Focused M15 backend checks **4/4 passed**; final internal database count **0**. Solution build **0 warnings/errors**; strict frontend TypeScript check and Angular development build passed (five existing font @import warnings). No new migration, deployed write, service restart, commit or push. Earlier M14 migration 018 deployed state not re-inspected; owner Development configuration preserved. Stop for owner UI/PDF testing using docs/modules/M15-customer-statements-handoff.md. Plan/source trace: docs/modules/M15-customer-statements-plan.md. API uses billing.read and existing tenant connection/grants; complete print uses one consistent read and refuses over 5,000 entries. Next recommendation after acceptance: separately scoped bulk statement printing by estate, not started.
# Latest: Customers Syncfusion grid — ready for owner UI retest (21 December 2026)

Owner requested Customers use Syncfusion with column ordering, sorting and Estate-only grouping. Implemented compact grid, drag column reordering, single-column header sorting, optional Group by estate, existing zero-charge highlight and modal actions. Existing filters and 15-row records/More remain; estate groups clearly represent loaded records. API sorting is whitelisted and runs before server paging, with stable tie-breakers and estate blocks when grouped. Customer registration/business writes are unchanged. Source CustomerList/designer copies compared identical; primary reused.

Focused customer backend checks **12/12 passed**, including sorting/paging/grouping and invalid sort rejection; final internal database count **0**. Solution build **0 warnings/errors**; strict frontend TypeScript check and development build passed (five existing font @import warnings). No new migration, deployed write, service restart, commit or push. Owner Development configuration preserved. Details/files/manual checks: docs/modules/M04-customers-syncfusion-handoff.md. UI acceptance pending; no next module started. Earlier M14/year-protection results below are historical and retained.

# Latest: current-year payments and previous-year protection — owner UI retest pending (21 December 2026)

Final owner clarification: **allow normal new customers and payments in the current year; protect previous years.** Customer registration code is unchanged. No annual membership freeze, snapshot or migration 019 was implemented. New annual rollover rows require active regular customers from the immediately previous list (2027 uses 2026); existing registration rows can still have missing bills completed. No older-year fallback or zero B/F for a missing prior member.

API and UI restrict regular payments, matching, direct month edits and payment reversals to the current EAT year. Posting/payment dates must be in that year; open months never fall back to older years. Older unmatched receipts may pay carried debt this year, with the original receipt date retained separately from posting date. Previous-year generation, opening/charges corrections and reversals are blocked, including for Admin. Historical reads/prints remain available and historical monthly views keep stored members after customer disablement.

Read-only investigation confirmed recursive B/F carries older debt. Three KijaniWaste accounts have 2025 closing balances totalling 4,100 but no 2026 row; they are excluded from direct 2027 rollover. No live balance repair or financial change was performed. Earlier preview counts below predate this eligibility rule.

**Verification:** Final full backend suite **168/168 passed, 0 failed/skipped**; internal database count **0**. Log: .artifacts/year-protection-final-full.log. Focused year/rollover/opening/payment checks 33/33 passed. Solution build: 0 warnings/errors. Strict frontend TypeScript check and development build passed (five existing font @import warnings). One earlier full run passed 167/168 with a disposable database-creation timeout; the affected protected-admin test passed separately without code changes. No deployed write, migration, restart, commit or push; owner Development configuration preserved. No new migration for year protection; existing 018 deployment state was not re-inspected.

**Handoff:** docs/modules/M14-mpesa-matching-handoff.md contains the current checklist, source/files and limitations; docs/modules/M13-year-cohort-lock-plan.md records the final clarified scope despite its historical filename. Deliberately load the updated Development API/frontend and retest current-year registration/payment/matching, old receipt posting, historical read-only actions and next-year rollover in a confirmed disposable tenant. UI acceptance remains pending. Next recommendation after acceptance: customer statements; not started.

# Latest: M-Pesa UI corrections and raw-message repair — ready for owner retest (21 December 2026)

Owner requested unmatched by default, submenu instead of tabs and repair of raw messages. Implemented both guarded submenu routes and default Unmatched filter. Reproduced Dapper's int/bigint record mismatch using KijaniWaste-compatible types in an isolated fixture; fixed the read projection and Unicode search without schema changes. Details/files/manual checks: docs/modules/M14-mpesa-matching-handoff.md, Owner follow-up.

**Current verification:** 15/15 focused backend checks passed; solution build 0 warnings/errors; strict frontend type-check and development build passed (five existing font warnings); internal database count 0. Earlier full 158/158 results below are historical. No new migration, deployed write, service restart, commit or push. Existing migration 018 deployed state not re-inspected. Reload frontend and deliberately restart updated Development API, then retest both M-Pesa submenu screens and filter defaults. M14 acceptance remains pending; no next module started.

# Previous M14 implementation checkpoint

Owner reported M13 tested and instructed continuation, then selected M-Pesa receipt matching and posting to regular billing (M14). M13 is owner accepted for progression; individual checklist outcomes were not supplied. M14 is implemented and awaits owner UI testing. Earlier acceptance/deployment records below are historical unless explicitly updated.

- **Delivered:** unmatched M-Pesa receipt action/modal, exact saved-name/phone suggestions (no automatic selection), searchable customer selection, open year/month selection, confirmed posting through M13 into Mobile money, existing receipt/effects/PDF details, audited reversal/unmatching and explicit rematching. A matching revision refuses stale dialogs even after match/reversal returns a receipt to unmatched.
- **Financial integrity:** receipt amount/code are server-controlled under row lock; posting, income, source status, provenance and audit share one transaction. A shared M-Pesa code guard and billing lock also protect invoice receipt posting, closing reproduced duplicate income across invoice and regular-payment paths. No invoice calculation/allocation or historical financial record was changed.
- **Source reuse:** primary and -lic matching forms/designers, services and models are identical; primary baseline reused. Archived quarterly/semiannual procedure definitions were inspected, but the accepted M13 lump-sum rule is reused instead of their defective period branches. No reference application was run or changed.
- **Verification:** final full backend suite **158/158 passed, 0 failed/skipped**, on SQL Server **12.0.2000.8**; focused matching/invoice/regular-payment run **28/28**. Full solution build **0 warnings/errors**; strict frontend type-check and Angular development build passed (five existing Google Fonts nested @import warnings). Test outputs are isolated under .artifacts/m14-solution and .artifacts/m14-tests; frontend build under .artifacts/m14-frontend-build. Final test log: .artifacts/m14-final-158-tests.log.
- **Corrections during verification:** missing matching routes first failed as expected (404); stale match/reversal replay first returned an unwanted 201; invoice/matching concurrent requests first both posted. All now have regression coverage. One full run exposed an existing random M09 fixture-date overlap (+99 from another fixture); dates now use deterministic non-overlapping intervals. Invoice tests use unique default synthetic M-Pesa codes rather than sharing QK1 across unrelated cases.
- **Cleanup:** post-run prefix check found one idle exact internal fixture, CristoreServicesManagement_Internal_5ec1a5df6a0d_B; removed only that database after validating its exact allowed name and absence of user sessions. Final broad internal-prefix count is **0**. No business database was altered for verification.
- **Migration:** **018_mpesa_billing_matching.sql — tenant scope, pending on all deployed databases**; applied only in fresh isolated fixtures that were deleted. Adds append-only receipt/payment provenance and runtime UPDATE(status) only. No master migration or applied-script edit. Earlier 016/017 deployed state was not re-inspected.
- **Handoff:** docs/modules/M14-mpesa-matching-handoff.md; plan/source trace: docs/modules/M14-mpesa-matching-plan.md. Deliberately start the updated Development API (pending migrations apply), then test M-Pesa > Payments using a confirmed disposable tenant. M14 browser/UI acceptance remains with the owner; bulk automatic matching and external sends were not implemented.
- **Preserved:** running API/frontend/Worker processes, deployed business data, owner appsettings.Development.json, account credentials and read-only references. No restart, commit or push. Branch remains feature/tenant-auth-ui-foundation at 7eaff9f plus uncommitted work. Next recommendation after M14 acceptance: printable customer statements by year; not started.

> **Picking this up (Codex or another agent)?** Start with docs/CODEX_HANDOFF.md (21 December 2026): branch state, what waits on the owner, how to test, and what to build next.

# Latest: M13 regular-customer billing and payments, ready for owner UI testing (19 December 2026)

- **Generate a year:** Customers › Billing. A preview with flags (credit carried, paid nothing, new customer, missing bills), then one confirmed Generate. Re-runs only fill gaps, and every run is logged per customer.
- **Payments:** regular-customer payments are written exactly as the desktop writes them, and recorded as income in the money accounts. Each payment shows "What was updated" (before → after). A reversal requires a reason and nothing is deleted. Accounts › Income lists all income.
- **Migration 014** only adds tables and permissions. It was applied in Development to tenant-a and tenant-b; KijaniWaste is untouched.
- **Tests:** backend 131/131 and the frontend build pass. Isolated test databases are now always dropped after the tests.
- **Handoff and checklist:** docs/modules/M13-regular-billing-handoff.md.

# Latest: M07 roles with default permissions, and users — ready for owner UI testing (19 December 2026)

- **Owner decisions:** scope is roles **and** users; live role permissions (role defaults + individual extras); Admin fixed with full access; the built-in User role defaults to every permission except Manage users.
- **Users and roles screen** (menu Users, Home card, `users.manage`):
  - Users tab: create with a temporary password (Generate; change required at first sign-in), edit role / enabled / extra permissions, reset password (unlocks, signs out). Your own account and the protected administrator can't be changed.
  - Roles tab: name and grouped permission checkboxes; create, edit and delete (unused custom roles only) are **Admin only**.
  - A non-Admin manager can only give roles and extras within their own permissions and can't change Admins.
- **Migration:** tenant migration 011 (Roles Id and unique name; role CHECK widened to any role in app.Roles; new app.RolePermissions seeded for User; built-in role trigger; app.ResetUserPassword procedure; least-privilege grants). SQL Server 2014 compatible.
- **Frontend fix:** sessions with a custom role were rejected as invalid; any role code is now accepted.
- **Docs:** handoff and checklist in docs/modules/M07-roles-users-handoff.md.
- **Verification:** backend 89/89 passed (2 new; existing "no permission" tests moved to a synthetic no-permission role, and the runtime-grant test now checks that passwords, stamps, usernames and peter stay unwritable); Angular production build passed. Development API restarted; 011 applied to tenant-a and tenant-b; `/api/roles` answers 401 when signed out. Nothing checked in a browser.
- **M11 accounts (expenses, payables, receivables, suppliers, types, services):** implemented, migration 012 applied in Development, 94/94 tests pass. Handoff: docs/modules/M11-expenses-payables-handoff.md.
- **M12 invoices, payments received and money accounts:** credit-customer invoices with PDF, payments by Cash / M-Pesa / Bank transfer applied to invoices, reversals, money accounts (Petty cash and Mobile money seeded, bank accounts added by users) shared with expense payments, receivables now invoice balances only. Migration 013 applied in Development, 115/115 tests pass, frontend build clean. Awaiting owner UI testing. Handoff: docs/modules/M12-invoices-receipts-accounts-handoff.md.
- **Next:** owner UI checks of M02.1–M10 and M07; commit when asked.

# M09 M-Pesa payments and raw messages — ready for owner UI testing (19 December 2026)

- **M09:** an M-Pesa menu item, Home card and screen with two tabs, porting desktop ProcessedMpesa and MpesaFullMessages.
- **Payments tab:**
  - date range (today by default), search, Unmatched only, server paging and the filter's total amount;
  - Excel (.xlsx, own writer, at most 50,000 rows);
  - delete, for **unmatched payments only** (owner decision): a required reason, moved to mpesa_details_deleted in one audited transaction.
- **Raw messages tab:** search by day and/or text.
- **Migration:** tenant migration 010 (runtime grants: payments SELECT/DELETE, deleted SELECT/INSERT, messages SELECT).
- **Docs:** handoff and checklist in docs/modules/M09-mpesa-handoff.md.
- **Verification:** backend 87/87 passed (4 new); Angular production build passed.
- **Next:** M07 roles with default permissions.

# M08 message templates, builder and test SMS/WhatsApp — ready for owner UI testing (19 December 2026)

- **M08:** a Messages menu item, Home card and Message templates screen (list with search and paging, icon edit), porting desktop SmsTemplate to dbo.TblSms.
- **Builder:**
  - placeholder toggles that insert at the cursor or remove;
  - a 160-character remaining counter;
  - a preview with example values that warns when the filled message is longer than one SMS.
- **Rules:**
  - Titles are upper-cased and unique for new templates and renames (the receipt flow finds PAYMENT RECEIPT by title).
  - Placeholder columns are derived from the text.
  - Stale 409, audit, no delete.
- **Migration:** tenant migration 009 (runtime grants only).
- **Test sends:** Test SMS (a live send of the desktop test text through the tenant's SMS API; key decrypted on the server only; 5 a minute; audited; needs the SMS cipher settings) and Test WhatsApp (opens WhatsApp Web) on the Settings SMS card, for `messages.send`.
- **Docs:** handoff and checklist in docs/modules/M08-message-templates-handoff.md.
- **Verification:** backend 83/83 passed (5 new; the SMS gateway is stubbed in tests); Angular production build passed.
- **Next:** M09 M-Pesa displays, then M07 roles.

# M10 M-Pesa API settings + SMS modem fields hidden — ready for owner UI testing (19 December 2026)

- **SMS:** the modem fields (COM port, baud, GSM timeout) are hidden from the SMS card and dialog by owner request; the stored values are kept and sent back unchanged for the desktop.
- **M10:** a fourth Settings card, M-Pesa API, porting desktop MpesaApiSettings to dbo.tblMpesaApiAuth.
  - Desktop required-field order.
  - Write-only key, secret and initiator password.
  - Stale 409; audit without secrets; Uploaded 0 on create and 1 on update.
  - The desktop's broken external password push is not ported.
- **Migration:** tenant migration 008 (runtime grants only).
- **Docs:** handoff and checklist in docs/modules/M10-mpesa-api-settings-handoff.md.
- **Verification:** backend 78/78 passed on isolated databases (1 new test plus the 403 and no-DELETE checks); Angular production build passed.
- **Next:** M08 message templates and builder (with test send), M09 M-Pesa displays, M07 roles.

# Owner UI rules and customers update (M04.1) — ready for owner UI testing (19 December 2026)

- **UI rules (all modules, recorded in docs/UI_RULES.md):** icon row actions; `-` in empty cells; X at the top right of every modal; Save and add another on the bottom left; Save, then a red Cancel.
- **Customers:** estate filter, then house no.; Active by default; sorted by estate, house no., house code; Account column hidden; Account date shown; new account dates limited to the current year (not future); tel numbers already used by anyone (tel or second tel) refused, checked as you leave the field and again on save. No migration. Details and checklist: docs/modules/M04-customers-handoff.md (M04.1).
- **Verification:** backend 77/77 passed on isolated databases (3 new customer tests); Angular production build passed with no warnings. Not yet checked in a browser; the running API still has the old build.

# M06 tenant settings — implemented, ready for owner UI testing (19 December 2026)

- **Owner redirect:** skip ahead to creation/update work: tenant details, roles with default permissions, message templates, M-Pesa displays, and the M-Pesa form. Batch plan and owner decisions: docs/modules/M06-M10-settings-roles-messaging-mpesa-plan.md (API settings form; write-only, desktop-compatible secrets; live role permissions; M-Pesa delete, test send and Excel included).
- **Implemented:** canonical company_details/tblsmssettings API with logo, write-only secrets (desktop-compatible SMS key cipher from server config only), version-token stale check, audit without secrets, and tenant migration 007 (batch permissions + grants; **not yet applied**). Angular Settings screen with three cards and modals.
- **Verification:** backend 74/74 passed (3 new); solution build 0 warnings/errors; Angular production build passed.
- **Next:** M10 M-Pesa API settings (same screen), then M08 templates (+ test send), M09 M-Pesa displays, and M07 roles.
- **Not yet done:** the restart that applies 006 + 007, the SMS cipher configuration (desktop values, server secrets only), and the owner manual checks (docs/modules/M06-tenant-settings-handoff.md).

# M05 opening balances — implemented, ready for owner UI testing (19 December 2026)

- **Trace:** desktop CustomerOpeningBalance and GeneralList (both sources identical) traced read-only and checked against live data. The desktop dialog had no year filter and contradictory statement handling, and it has never left a statement trace in universal.
- **Owner decisions:** selected year only; set the OB line amount (insert with IsOpeningAcc=1 if missing); reason required and audited; charges mode included. Interpretation (from the data): the OB line follows its own bill year, and the customer charge follows the latest year only (see the plan).
- **Implemented:** canonical dbo.balance API with year list, search/estate filters, opening and charges corrections in one transaction, stale-edit 409, audit with reason, the new opening-balances.write permission, and tenant migration 006 (widened permission CHECK + column-level statement amount grant; **not yet applied**). Angular screen and modals.
- **Verification:** backend 71/71 passed (5 new); solution build 0 warnings/errors; Angular production build passed.
- **Not yet done:** the API restart that applies 006 (API PID 43048 still runs the M04 build), and the owner manual checks (docs/modules/M05-opening-balances-handoff.md). Test in tenant-b; tenant-a holds real balances.

Plan: docs/modules/M05-opening-balances-plan.md. Handoff and checklist: docs/modules/M05-opening-balances-handoff.md. Uncommitted on feature/tenant-auth-ui-foundation. M04, M03, M02.1 and peter UI checks are also still pending.

# M04 customers — implemented, ready for owner UI testing (18 December 2026)

- **Trace:** customer module traced read-only (both desktop sources identical) and checked against live data. Desktop defects confirmed in data: 699 bare house codes from the edit bug, first-payment-month reset on edit, non-atomic create.
- **Parity question resolved:** missing 2024 zero OB lines are explained by the InvoicingService cleanup before IsOpeningAcc existed.
- **Owner decisions:** full create parity (OB line + Cash/Monthly balance row); opening balance read-only after create; estate change gives a new house number; Excel later.
- **Implemented:** canonical dbo.customer API with an atomic create, stale-edit 409, audit, tenant migration 005 (runtime grants, not yet applied), and the Angular customers list and wide modal.
- **Verification:** backend 66/66 passed; solution build 0 warnings/errors; Angular type-check and production build passed.
- **API restarted (owner-approved):** stopped PID 18492; new Development API PID 43048 (log .artifacts/dev-api/m04.stdout.log). Startup **applied 005 to tenant-a (universal) and tenant-b (Test)**; grants verified (no DELETE). Readiness 200 direct and via :4200; /api/customers 401 signed out. No customer data changed: both tenants still have 2,104 customers and next account 103349.
- **Not yet done:** owner manual checks (docs/modules/M04-customers-handoff.md). Test creates in tenant-b; tenant-a writes real financial rows.

Plan: docs/modules/M04-customers-plan.md. Handoff and checklist: docs/modules/M04-customers-handoff.md. Uncommitted on feature/tenant-auth-ui-foundation. M03, M02.1 and peter UI checks are also still pending.

# Protected tenant administrator (earlier, 18 December 2026; M04 at the top is the latest)

Owner requested one protected peter administrator per tenant and seeded Admin/User roles. Implemented additive tenant migration 003_protected_administrator.sql, self-only password API, first-login access gate, hidden account listing, and mandatory Angular password modal. Existing accounts/business data preserved; no role promotion of existing accounts. Future tenant initialization uses the same migration sequence. UI manual acceptance pending.

See docs/modules/protected-tenant-administrator.md for scope and manual steps.

Recorded 18 December 2026:

- Full backend suite on fresh isolated SQL Server 2014 databases: **57 passed, 0 failed, 0 skipped** (27 s), including the new ProtectedAdministratorTests end-to-end check (forced change, self-only change, hidden from other Admin, immutable role/flag/delete, replay keeps changed hash, tenant-b independent). Separate temporary artifacts; running API untouched.
- Full solution build: **0 warnings, 0 errors**. Frontend `npx ngc -p tsconfig.app.json --noEmit`: success.
- Development startup (API PID 28300, log .artifacts/dev-api/protected-admin.stdout.log) verified master 0001/0002 and tenants 001/002, and **applied 003_protected_administrator.sql to tenant-a (universal) and tenant-b (Test)**. No other accounts changed or promoted.
- Owner UI manual testing of M02.1 and the peter password flow: **not yet performed** (owner will test later; work continues meanwhile).
- Note: the initial peter password is shared across tenants and appears in test source; it is only usable until the mandatory first-login change. Change it in every tenant before any non-local exposure.

Known issue (deferred by owner): API logs show the SQL Server connection negotiating **TLS 1.0**. Investigate SQL Server 2014 TLS 1.2 support/client settings later; no change made.

# M03 estates — implemented, ready for owner UI testing (18 December 2026)

Owner chose to continue before M02.1 manual testing.

- **Trace:** the estate module in both desktop sources (identical) and the canonical dbo.estate schema were traced read-only.
- **Owner decisions:** Start No fully editable; filter on code or name; prototype estate endpoints replaced (app.Estates table kept); scope was backend, then UI.
- **Implemented:** the canonical dbo.estate API, validation with the desktop defects fixed, stale-edit 409, audit, tenant migration 004 (runtime grants, not yet applied anywhere), and the Angular estates list and modal.
- **Verification:** backend 61/61 passed; solution build 0 warnings/errors; Angular type-check and production build passed.
- **API restarted (owner-approved):** stopped old PID 28300; new Development API PID 18492 (log .artifacts/dev-api/m03.stdout.log). Startup verified 001–003 and **applied 004 to tenant-a (universal) and tenant-b (Test)**; both now grant app_runtime SELECT/INSERT/UPDATE on dbo.estate. Readiness 200 direct and via :4200; /api/estates 401 when signed out. No estate data changed.
- **Not yet done:** owner manual checks (docs/modules/M03-estates-handoff.md).

Plan: docs/modules/M03-estates-plan.md. Handoff and checklist: docs/modules/M03-estates-handoff.md. Uncommitted, on branch feature/tenant-auth-ui-foundation. M02.1 and peter UI checks are also still pending.

# Progress — where we are and what is next

Updated: 18 December 2026. Shared checkpoint for Codex and Claude Code. Read AGENTS.md, CLAUDE.md and docs/MODERNIZATION_RULES.md first.

## Where we are

**Current phase: M02.1 UI — tenant login and shared workspace shell implemented; ready for owner manual testing.**
**Next: owner checks M02.1 using docs/modules/M02.1-ui-handoff.md. Fix reported issues before the next UI/business part.**
**Owner acceptance: UI/business modules have not yet been manually accepted. Internal success is recorded separately.**

The owner's latest instruction authorizes internal backend tests and continuing verified backend parts. The owner resumes manual testing when UI work starts. This supersedes the earlier manual-only backend stop gates. No browser/UI suite, deployed migration or process restart was authorized merely for verification.

| Area | Current status | Next action |
|---|---|---|
| Source/rules | Primary WinForms plus UniversalServices-lic compared for login; selected primary files identical; read-only references preserved | Keep porting actual existing workflows and canonical tables |
| M01.1 registry/routing | 14 focused checks passed on isolated SQL Server 2014; reproduced original CHECK failure before correction | Keep fail-closed context and verified database routing |
| Local master | Read-only inspection found corrected Code_v2 CHECK enabled/trusted and tenant-a/universal, tenant-b/Test registered | Owner deployment/checksum state remains separate from metadata inspection |
| M01.2 login/session | Candidate tenantCode required; cookie binds tenant ID/code/version; active registration/user/stamp checked every request; no HTTP Application fallback | Final backend regression, then typed frontend integration |
| M01.3 Admin/grants | Trusted tenant role; Admin needs zero grants; role migration now applied in both local tenants | Existing universal account can be tested; Test has no web accounts |
| M02.1 UI | Reactive tenant login, typed session/API, top menu/module hub, shared dialogs and bounded viewport implemented | Ready for owner manual checks; list/business forms remain later parts |
| M03–M05 business ports | Existing app estate/customer/opening prototypes preserved, not canonical WinForms ports | Trace and port estates, then customers, then opening balances separately |
| Billing/payments/jobs | Not activated; Worker heartbeat only | Wait for accepted modules and understood financial/reconciliation rules |

## This session

- Updated shared rules to permit focused internal backend verification and progression to the UI handoff.
- Added isolated SQL fixtures and routing/authentication/authorization checks; existing useful regression checks now use fresh internal databases rather than the existing Test database.
- Initial routing run: 14 passed. Tenant routing/auth run: 19 passed.
- First complete backend run: 46 passed, 1 failed because the new runtime-role assertion expected object error 229 for a column denial (actual 230). Corrected the assertion; denial itself worked.
- Final complete backend suite: **48 passed, 0 failed, 0 skipped**, against actual local SQL Server 2014 (12.0.2000.8), 25 seconds test duration. Full solution build: **0 warnings, 0 errors**. Both used separate temporary artifacts.
- Internal fixtures use only newly created CristoreServicesManagement_Internal_<random> databases with synthetic rows and are retained for inspection. No deployed business data, reference repositories, running apps, financial records or jobs were changed.
- Applied baseline migration files remain unchanged. No commit/push or app restart performed.
- Retained fixture sets (each has Master/A/B): 93eb2877b037, 1409548ffeab, 19e04c833d3a, 8d8bcbeaea7b, 3aff10b0529a, 6f97789f8fa2. These 18 newly created databases contain synthetic evidence only; no automatic destructive cleanup was performed.

## Migrations and deployment

| File | Scope | State |
|---|---|---|
| master/0001_tenant_registry.sql | Master/control-plane | Existing owner-applied foundation, preserved byte-for-byte |
| master/0002_fix_tenant_code_validation.sql | Master/control-plane | Applied/verified and journaled by the newly authorized Development startup migrator |
| database/universal/001_web_foundation.sql and original isolated 001 | Existing tenant prototype/security baseline | Preserved; do not rerun one foundation over the other |
| database/universal/002_web_roles.sql | Each tenant's secure web identities | **Applied and journaled in universal and Test** by Development startup |

The role migration adds RoleName default user, a strict role CHECK and role-change audit trigger. No existing account is auto-promoted and no dbo.user passwords/IDs are changed. A new migrate-file operator mode journals one upgrade against the existing selected database, avoiding replay of its different foundation. Bootstrap for an empty identity table now creates Admin with no individual grants.

Development configuration uses Master/TenantOne/TenantTwo matching the owner's local registrations. HTTP no longer reads Application. Existing old cookies must reauthenticate. The new frontend sends tenantCode and expects the tenant-bound server session. The previous prototype is preserved without an active route. Development API startup now applies and verifies prerequisites automatically; Production deployment remains explicit.

## M02.1 UI session

- Owner requested continuation. Implemented the bounded tenant-login/shell/dialog plan in docs/modules/M02.1-ui-plan.md; handoff/manual checklist is docs/modules/M02.1-ui-handoff.md.
- New active client: HttpClient API and centralized safe errors/CSRF, in-memory AuthService, reactive company login, server-session restoration, mirrored Admin/grants, lazy Home route, dark horizontal navigation/account dropdown and honest module cards.
- Authenticated requests carry the server-confirmed company code so a different tenant cookie from another browser tab cannot silently redirect a stale screen's action. No browser-trusted database authority or automatic mutation retries.
- Shared native dialog/message/confirmation controls have explicit actions, safe cancel focus, reference-counted locking and no outside dismissal. Login/module/modal content is bounded for internal scrolling.
- Preserved the earlier inline prototype under frontend/src/app/prototype; no route exposes it. No business-module SQL/API changes or financial posting.
- Angular compiler check passed. Final production build succeeded without warnings/errors: initial bundle 348.49 kB (estimated transfer 92.58 kB), plus lazy Home 2.61 kB; output in the temporary UniversalServicesV3-m02-1-frontend-build folder. No browser/UI suite or manual pass claimed.
- No deployed migrations, database writes, account promotion, process restart, commit or push in this UI part. Existing pending tenant migration is still required before updated API/client testing.

## What is next

1. Development startup migrations are complete locally. API is running on https://localhost:7115; frontend proxy readiness returns 200. Retry company tenant-a with its existing secure web account. No automatic account promotion.
2. Start API/frontend deliberately and manually check M02.1 login, session/tenant/Admin, dialogs/keyboard/cancel and short/narrow/zoom scrolling using docs/modules/M02.1-ui-handoff.md.
3. Record owner results and fix M02.1 issues. Stop here before the next part; no owner UI acceptance has been reported.
4. After acceptance, consider M02.2 shared table/pager/form conventions and trace the canonical estate port. Later port estates → customers → audited opening balances from existing WinForms/schema, completing and owner-testing each module.

## Repository and preserved history

Repository: https://github.com/bitasolutions/CristoreUniversalServicesWeb.git — main tracks origin/main. e999c48 and 7572dba were previously published under explicit owner approval. Current backend changes are uncommitted/unpushed. Secrets, backups, raw evidence and generated output remain ignored.

The previous detailed M01.1/manual-only checkpoint is retained in docs/modules/M01.1-progress-history.md as history. Earlier plans, prototype reports and no-tests rules are superseded where they conflict with the latest owner instruction. Never drop tables/columns, erase history, edit applied migrations, activate financial posting or change the read-only desktop/salon repositories.

## Latest correction — localhost HTTPS privacy warning

Owner requested fixing https://localhost:4200. Diagnosis: Angular served an auto-generated untrusted Vite certificate rather than the already trusted ASP.NET localhost certificate. Configured explicit sslCert/sslKey paths and npm prestart preparation via tools/Prepare-FrontendHttps.ps1. Exported only the existing trusted certificate into ignored, access-restricted secrets/https; no trust-store additions or validation bypasses.

Restarted only the identified frontend server as required for this repair (current PID recorded in ignored .artifacts/https/frontend.pid). API/Worker/databases were untouched. Normal HTTPS validation succeeded and GET / returned 200 with CN=localhost, valid through 17 November 2027. Startup hook verification and configuration deduplication are complete; no browser/UI acceptance is implied. Existing pending tenant migration and owner M02.1 checks remain the next gate.

## Historical login issue — resolved by Development startup below

Owner reported SQL error 207, Invalid column name RoleName. Read-only verification confirms universal has app.Users and app.SchemaJournal with only 001_web_foundation.sql recorded; RoleName is absent. Reviewed upgrade 002_web_roles.sql SHA256: 6F0C52FA890208E2742F3EA7B5AB6806B011FA14B5628EB017895365B279C4C6. At that checkpoint, migration execution awaited authorization. The newer owner instruction below authorized Development startup application and resolved this issue.

Correction to earlier setup assumptions: read-only metadata now shows CristoreServicesManagement_Test has no app.Users, AuditEvents or SchemaJournal. Its tenant-b binding proves routing/connectivity only; authentication there needs explicit foundation provisioning before the role upgrade. Do not run migrate-file against that unmanaged/empty database or mark its web schema ready. Limit the current proposed repair to universal.

## Latest owner instruction and completed fix — Development startup migrator

Owner explicitly requested automatic migrations when the app runs in Development, adapting the salon reference. This supersedes the earlier pending-approval/manual-before-start requirement for Development. See docs/modules/development-migrator.md for source files, safeguards and configuration.

- Added SqlDatabaseMigrator and embedded numbered SQL resources; adapted the salon master-first/active-tenants sequence to SQL Server 2014 and database-per-tenant validation.
- Startup runs before listening only for Development plus DevelopmentMigrations:Enabled=true (enabled in Development settings). Production, Staging, Testing and Worker startup do not run DDL.
- Existing journals/raw hashes are preserved; application locks serialize concurrent runs; each script/checkpoint commits transactionally. Changed hashes, ambiguous/unmanaged schemas and mismatched bindings fail startup. Existing older dbo journal baselines remain supported.
- Focused startup tests initially passed 7/7. Full final backend suite passed **56/56, 0 failed/skipped**, including the added legacy-journal/unmanaged-schema case. Full solution build succeeded with **0 warnings/errors**. Isolated synthetic fixtures retained; no UI suite run.
- Ran the newly built Development API under the owner's authorization. Master now journals 0001/0002; universal now journals 001_web_foundation and 002_web_roles; the previously empty Test now journals its additive web foundation and roles in app.SchemaJournal.
- Verified RoleName column length 100 bytes in both tenant app.Users tables; normal HTTPS readiness returned 200 directly and through https://localhost:4200/health/ready. No credential login attempts or business/financial transactions were generated in the deployed databases.
- No account seeds, Admin promotion, legacy password changes, data imports, dropped tables/columns or edited applied migration files. Test has **zero web users**: its tenant-b account must be provisioned deliberately before login there.
- Development API is running from temporary UniversalServicesV3-startup-migrator artifacts, PID 39580; stdout/stderr/PID under ignored .artifacts/dev-api. Frontend/Worker were not restarted in this part. Stop the existing API deliberately before launching another on its ports.
- Shared rules and development instructions now record automatic Development migrations; no additional approval is needed each startup. Production migration execution still remains an explicit operator action.

Current next action: reload https://localhost:4200 and retry tenant-a login; continue the owner M02.1 manual checklist. No owner UI acceptance recorded; no commit/push performed.
