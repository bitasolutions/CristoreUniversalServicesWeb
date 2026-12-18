# Cristore Services Management — modernization and implementation plan

Date: 18 December 2026. Status: owner clarified modernization by porting existing code/schema; module-by-module manual acceptance now governs delivery.

> **Current rules supersede the earlier proposals below.** Read [AGENTS.md](AGENTS.md), [modernization rules/workflow](docs/MODERNIZATION_RULES.md), [UI rules](docs/UI_RULES.md), [current checkpoint](PROGRESS.md) and [module sequence](docs/RECOMMENDED_PHASES.md). Preserve the existing WinForms business implementation and tenant database structure, making minimal compatible changes. Do not add/run automated tests. Complete one module and wait for owner manual acceptance. Every database update is a new additive migration; never drop tables/columns. Angular/Tailwind uses top menus/module cards, no sidebar, modal forms with no outside-click dismissal, and internal panel scrolling instead of page scrolling. One public URL serves isolated databases per tenant. Trusted tenant Admin has full access without individual permission grants. Security and tenant boundaries still apply.

The source findings, prior proposals and execution history below are retained for provenance. Replacement-domain/schema proposals, wholesale financial normalization, parallel prototype business tables and automated-test roadmaps are not current implementation instructions. Current module decisions must trace and reuse the existing desktop code/schema. The separately added app prototype objects remain in place and must not be dropped as cleanup.

Scope decision (18 December 2026): ApiWap is excluded from the new application. Do not implement or migrate its adapter, test-send controls, provider selection, credentials or default endpoint. Historical ApiWap findings below remain as evidence about the desktop reference only. Keep the original desktop repository read-only. Evolution API remains a candidate subject to contract verification; the current instruction authorizes discovery and foundation work in UniversalServicesV3, with financial migration and posting gated by evidence.

## 1. Scope, identity and evidence limits

Reference repository: `D:\project\ServicesProjects\sqlserver\UniversalServices`.

Additional owner-specified desktop reference: `D:\project\ServicesProjects\sqlserver\UniversalServices-lic` (read-only). Compare relevant module code with the primary reference and document source/version differences before porting; do not execute its startup/upgrades or infer new licensing requirements from the directory name. See docs/REFERENCE_REUSE.md.
Baseline HEAD: `a8535362e034fbe99bc9cdcd3db19588af408103`. Analysis includes existing uncommitted changes in `Frm/Communication/SendSms.cs`, its designer, and `Services/Repositories/CommunicationService.cs`. These changes were already present and were not modified. Findings describe the working tree, not just HEAD.

The main window title is **Cristore Services Management** (`MainApplication.Designer.cs:1161`); assembly product is UniversalServices (`Properties/AssemblyInfo.cs:12`). Cristore Systems Solutions is the vendor title. Proposed solution/namespace: `CristoreServicesManagement`, with the existing customer-facing name preserved. No REA naming.

One solution and one C# project were discovered recursively in the workspace. `UniversalServices.sln` references `UniversalServices.csproj`, a WinExe targeting .NET Framework 4.7.2. Folders named SmsGateway.Client and EvolutionApi are compiled parts of that executable, not independent services. CS/Common contains no additional project found by the inventory. Telerik, Guna, DotNetBar, FastReport, Autofac, Dapper and Selenium dependencies make this a desktop application, not a backend service despite the directory name.

This is direct source analysis: startup, dependency registration, repository implementations, representative complete forms, critical payment/billing/messaging flows, event bindings, models, report queries and upgrade code were read. Some list/report screens were inspected through their calls and implementation searches rather than exhaustive review of every designer statement. No running application, production SQL instance, database backup, provider account or external server source was inspected. No source was executed: startup performs database upgrades and default-user creation. No provider messages were sent. Source findings are not claims about deployed configuration or successful production delivery.

No standalone SQL scripts or backup files were found by the scoped inventory. Upgrade001/002 are partial schema changes, not a complete database definition. Stored procedure bodies, views, triggers, SQL Agent jobs and database constraints cannot be inferred completely from callers. These remain explicit discovery gates. The earlier assignment referenced by the request is not included in this conversation; this document covers the deliverables expressly requested here.

## 2. Existing architecture and workflows

`Program.Main` prevents a second local process and launches MainApplication. The main form loads file-based SQL settings, resolves services through InstanceFactory/Autofac, creates an SMS gateway wrapper and displays company information. ModuleRegister.Load calls Upgrade.Factory.Build, which executes schema changes. Forms call repositories and also contain SQL, business calculations, validation, provider calls and UI manipulation. Repositories themselves reference Telerik controls and display message boxes. There is no clean boundary for reuse by an API.

Database access is already largely Dapper: SqlConnection, Dapper.Transaction and a generic Dapper.Database helper. Model Table/Key annotations do not themselves imply Entity Framework. The target will use explicit Dapper queries and commands exclusively, including authentication persistence, queue storage, migrations and reporting data retrieval.

### Traced business flows

| Flow | UI and rule | Service/database effects | Target improvement |
|---|---|---|---|
| Customer onboarding | Customer.SaveCustomer; name, M-Pesa name, contact, status, category, payment period and first month required | CustomerService save, separately increment global/estate codes, insert opening statement, optionally monthly balance | One transaction for identity allocation, customer, opening entry and billing setup; explicit start date across year boundary |
| Estate maintenance | frmEstate requires name, unique code, positive charges | EstateService generic save and read/modify/write counter | Database uniqueness excluding the edited row; safe atomic number allocation; effective-dated default charges |
| Cash recurring billing | GeneralList creates yearly balances; periods map to 1/3/6/12 months | InvoicingService writes balance/quarterlybalances/semiannualbalances/annualbalances and customer_statement | One recurring charge schedule with configurable cycle, due dates and preview; idempotent server automation |
| Manual collection | GeneralList grid edit requires payment mode; opening balances separately editable | UpdatedPaid overwrites monthly amount, paidtoday and statement; dynamic month column | Explicit receipt/allocation/reversal workflow; financial corrections retain audit history |
| Credit invoicing | InvoiceGenerator lists credit customers, requires items/customer, positive total, nonfuture date; delivery mode variant | SaveInvoices writes items, summary, codes, delivery or statement/history | Separate draft/posted invoice and delivery lifecycle; calculate totals on server |
| Credit invoice payment | InvoicePayment orders outstanding entries by ActionDate and distributes payment | Payment writes invoicehistory, customer_statement, invoice_summary, paidtoday and invoicepayment | Deterministic oldest-due allocation, explicit unallocated credit, transaction and idempotency key |
| M-Pesa reconciliation | MatchPayments matches payer name/contact, permits manual mapping/period selection and auto-clear | CustomerService.FlagMPesaAsMatched updates period balances, raw payment status, statement, paidtoday; optional tblReceipt insert | Durable inbox, duplicate protection, confidence-based match suggestions, reviewed ambiguous matches and atomic posting |
| Receipt notification | MatchPayments.SendReceipt loops unsent rows | CommunicationService.SendMessage; flags/deletes or truncates receipts | Transactional notification outbox retained through delivery lifecycle |
| Expenses | AddExpense requires selected category, amount > 0, nonfuture date | ExpensesService saves monthly_expense; category CRUD | Validated API, actor from session, audited correction and reporting |
| Statements | StatementView filters account/year, joins memo to M-Pesa transaction number | Direct Dapper query of customer_statement | Stable transaction links, ordered running balance, opening/closing reconciliation |
| Bulk communication | SendSms filters active customers by estate/road/name, selection and preferences | Template rendering, balance calls per customer, shared sending table and HTTP/gateway loops | Campaign draft, audience preview, consent validation, durable per-recipient jobs and delivery tracking |
| Imported custom SMS | CustomMessage imports Excel/CSV; first cell is destination | SendCustomMessage POST to company ServerUrl `/api/Sms/custom/send` | Unified campaign import with schema mapping, errors, deduplication, preview and persisted progress |

### Valid rules to preserve and clarify

Preserve customer accounts, estates, house/gate, road, payer aliases, active status, cash/credit distinction, charges, billing periods 1/3/6/12, first billing month, opening balances, payment modes, historical dates and channel preferences. Preserve positive service/estate charges, positive payments/expenses and existing nonfuture date checks. Customer registration inherits estate charges but permits its own charges. Company configuration decides whether current or next month starts billing. A December next-month selection currently wraps to January without a clear year transition: target uses a full date.

Do not automatically preserve the requirement that every customer have an M-Pesa name; distinguish confirmed business necessity from a matching convenience. Validate phone numbers without assuming every string's last nine digits is a valid Kenyan number. Preserve source text alongside normalized contact data. Do not infer permission to send SMS from WhatsApp permission.

## 3. Feature parity and redesign matrix

| Existing screens/modules | Current evidence | Web module / treatment | Acceptance condition |
|---|---|---|---|
| MainApplication, UserLogin, User/UserList | Desktop login, encrypted password equality, role text | Identity and administration; replace implementation | Disabled users denied; server permission tests; audited account management |
| DbConnection, CompanyDetail, license screens | Local file settings, company branding, desktop license checks | Restricted server configuration and company profile; license requirement needs business decision | No credentials in browser; branding retained; entitlement policy documented |
| frmEstate/EstatesList | Estate code, sequence and charges | Estates | Unique codes and safe edits under concurrency |
| FrmService/ServicesList | Service name/positive charges | Service catalogue | Price validation and references survive changes |
| Customer/CustomerList/FindCustomer | Customer profile and filters | Customer directory and detail workspace | Create/edit/search, balances, communications and timeline in one workspace |
| GeneralList, CustomerOpeningBalance | Yearly monthly grid, BF/payment edits | Billing overview and adjustments | Explainable balances, audited corrections; no truncate control |
| QuarterLyPending, HalfYearlyPending, YearlyPending | Separate period tables and screens | One receivables module with cycle filters | All four cycles reconcile to approved examples |
| InvoiceGenerator, InvoicesSummary | Credit invoices and delivery variant | Sales invoices and deliveries | Correct line totals; unique numbers; atomic post |
| InvoiceBalances, InvoicesBalancesList, InvoicePayment | Outstanding invoices and allocation | Collections | Partial/full payments and unapplied credits reconcile |
| PaidInvoices, PaidByDate | Paid history and date reporting | Receipts and cashbook | Date/mode/customer filters; amounts reconcile |
| MpesaFullMessages, ProcessedMpesa | Raw and parsed transaction lists | Payment inbox | Raw evidence retained; duplicates/parse failures visible |
| MatchPayments, FlagMatchedMpesa | Match/manual/auto-clear workflows | Reconciliation | No double posting on repeat or concurrent processing |
| ExpenseType/List, AddExpense/ExpensesList | Expense classification and recording | Expenses | Categories, positive amounts, dates, actor audit |
| SendSms, SmsTemplate, SmsSettings | Configurable SMS, templates, gateway and dormant WhatsApp path | Communications centre | Preview/send/schedule/cancel/retry with channel-correct consent |
| WhatAppApiAuth | ApiWap test and Evolution instance operations | Integration administration | Provider configuration/test isolated from campaigns; explicit provider selection |
| CustomMessage | Excel/CSV and remote SMS proxy | Campaign import | Row errors and duplicate suppression before enqueue |
| StatementView, report viewers and previews | Telerik object reports and FastReport FRX | Reports | Consistent data contracts, print/PDF and export with permission checks |
| Notes/follow-ups/reminders | No dedicated implementation found by source search | New task/timeline/automation module | Persistent assignment, due date, completion, recurrence and escalation |
| Background operations | Form timers/pollers and loops | Independent Worker host | Continues with all browsers and desktop sessions closed |
| Email | SendEmail throws NotImplementedException | Exclude from initial parity unless approved | No nonfunctional email controls |

Notes/follow-ups are proposed additions. customer_statement.memo, StatementComment, ExpenseMemo and license.note are financial/administrative fields, not evidence of a task management module. Do not reinterpret them as task records during migration.

## 4. Messaging: implementation and reachability

### Provider and caller evidence

1. **Configurable HTTP SMS provider**: CommunicationService.SendMessage (`:120`) builds ApiKey, PartnerId, ShortCode, Mobile and Message from tblsmssettings, decrypts the API key and POSTs to configured ApiAddress. Balance uses `/api/services/getbalance`. Callers include SMS settings test, SendSms.ApiBulkSend and MatchPayments.SendReceipt. The request shape resembles common reseller APIs, but the vendor cannot be established from these fields alone; do not label it Africa's Talking or another named vendor without deployed configuration evidence.
2. **SMS Gateway App**: SmsGatewayClient uses Basic authentication and `POST messages` with message/phoneNumbers/simNumber; supports inbox, message status and webhook registration. SmsGateWayService loads settings.json/profiles.json or legacy App.config and selects local/cloud profiles. Exact deployed host/operator and product identity are configuration-dependent.
3. **Current primary button routes to SMS**: SendSms.Designer.cs:227 binds btnSendWhatsApp.Click to radButton4_Click. The handler calls SendWithSmsGateway(false) at SendSms.cs:968; SendWithWhatsAppV1 is commented at :967. ApiBulkSend's optional second path also calls SendWithSmsGateway(true), not the WhatsApp sender (:539–540). BuildDbMessages uses WhatsNumbers (WhatsAppAllowed), so SMS gateway recipients can be selected using WhatsApp preferences. This is a channel/consent defect, not intended parity.
4. **ApiWap**: ApiWapService posts `/whatsapp/send-message` with bearer key, text, phoneNumber and type. Upgrade002:115 supplies default `https://api.apiwap.com/api/v1`. WhatAppApiAuth contains a real test caller. SendSms has an adapter branch, but the current primary send event bypasses it. Config defaults prove an intended provider, not active production use.
5. **Evolution API**: EvolutionService implements instance creation/connect/logout/delete, QR, websocket QR events, number checking, text and PDF/media calls. WhatAppApiAuth calls it; SendSms contains a sending branch controlled by IsThirdPartyWhatApp. Its normal bulk entry path is currently bypassed. Text PENDING is treated as success; that is acceptance, not delivered status. PDF media requests use `document/pdf`, which needs contract verification. Keep this as a candidate adapter, not assumed reusable production behavior.
6. **Selenium/WhatsApp Web**: WhatsAppService/WebDriverFactory and SendKeys/browser launching exist. MainApplication startup is commented. SendSms.StartWhatAppService dereferences _whatsAppService, but its inspected form code has no construction of that object. It is an incomplete legacy path. Retire browser automation and keystrokes from the server design.
7. **Custom SMS proxy**: CustomMessage calls company ServerUrl `/api/Sms/custom/send`; treats HTTP 200 as success. No corresponding server implementation exists in this solution. Determine whether this is still required before removing or retaining an adapter.

### Confirmed reliability problems

| Evidence | Consequence | Required target behavior |
|---|---|---|
| SendBatchWithProgressAsync calls RefreshGrid after SendSingleMessageAsync; RefreshGrid calls FlagSent regardless of success (:440–470, :780–825) | Dormant WhatsApp workflow would mark failures/offline messages sent and undermine its retry pass | Return structured send result; persist accepted/failed separately; never unconditional flag |
| CommunicationService.SaveSending truncates tblWhatsAppSending (:326); getters only return today's unsent rows (:362) | Campaigns overwrite each other; earlier unsent work disappears from retrieval | Immutable campaign IDs and persistent recipient jobs, no shared truncate |
| FlagSent updates by CustomerId (:373) | Multiple messages for one customer marked together | Update unique message ID and lease token |
| QueuedMessage has varchar date/status/message, insert in CustomerService:378; no consumer found | Offline queue does not establish unattended retries | Typed due time, attempts, lease, durable consumer and dead-letter handling |
| CampaignSender:117–150 flags tblWhatsAppSending after any returned MessageState | Acceptance can be mislabelled sent; SMS coupled to WhatsApp storage | Channel-neutral queue, normalized response and delivery events |
| MatchPayments.SendReceipt deletes completed rows and treats non-01 as success | Delivery history lost; weak success classification | Retain provider ID, attempts, accepted/delivered/failure timestamps |
| SMS_Message truncates to 159 characters | Silent loss of template content; no encoding/segment awareness | Preview encoding/segment count and estimated cost; explicit length policy |
| SmsGateWayService.ProcessMessage:268 calls possibly null _validationHelper; application uses one-argument constructor | Inbound processing can fail before validation | Inject required parser/validator; durable inbound inbox |
| Its `_processMpesaService.MessageProcessing` call is commented | Receiving an SMS does not establish persisted M-Pesa ingestion | Real parser/ingestion transaction with poison-message review |
| InboxPoller uses process memory HashSet/cursor | Restart and duplicate delivery not durably controlled | SQL provider-event uniqueness and persisted checkpoint |

### Reuse versus replacement

Reuse business concepts: template fields, payment receipts, payer/account links, customer channel preferences, per-recipient personalization, provider message IDs, cancellation, throttling, profile capabilities and inbox overlap. Extract and test pure template/validation logic before reuse. Reimplement HTTP adapters with typed HttpClient, cancellation, bounded timeouts, structured results and secret-safe logs. Do not transplant UI-bound services, error-string parsing, global state, shared sending tables, SendKeys, random sleeps or silently swallowed exceptions.

ApiWap is removed from the target scope by user instruction. Its adapter, tests/configuration UI, credentials and endpoint defaults must not be carried into the new application. Preserve historical message records and provenance without importing ApiWap secrets or automatically replaying its pending messages. Evaluate Evolution API after confirming the installed provider contract, account ownership, delivery callbacks and operational requirements, and require contract/security/reliability tests before reuse. No new provider is asserted to be configured. Bulk SMS supports the current HTTP API and gateway through adapters if required. One campaign chooses a channel and provider; fallback to another channel requires an explicit policy and that channel's permission.

## 5. Technical debt and financial integrity risks

| Priority | Finding and source | Resolution |
|---|---|---|
| Critical | Default administrator bootstrap with fixed credentials, MainApplication.SaveAdmin:96; date-derived privileged login, UserLogin and UserService.VerifyLicenseActivation | Controlled one-time bootstrap, salted password hashes, reset migration, server policies; remove alternate login |
| Critical | CustomerService.FlagMPesaAsMatched checks trxUsed but quarterly/semi/annual mutation occurs before guard | Unique external payment key, atomic transaction, lock/read-before-post for all cycles |
| High | AnnuallyBilling writes charges*3 (:740); SemiBilling writes charges*3 twice (:788), while BillAmt is charges*12 | Approve expected examples and reconciliation adjustments; never rewrite history silently |
| High | Multiple balance formulas in GeneralList, InvoicingService and CommunicationService; special 2023 branches and current-clock dependency | Single as-of-date balance computation, historical frozen entries and golden examples |
| High | Global counter read then separate increment in customer creation; payment_code read with no increment found in Payment | Atomic transactional allocation, database uniqueness; preserve old display numbers with provenance |
| High | UpdatedPaid dynamically interpolates month column and deletes zero/nonpositive statement/payment rows globally (:167–270) | Fixed command contracts, explicit corrections/reversals; no data cleanup inside unrelated payment command |
| High | RemoveAllData truncates balance (:274); GeneralList guards by fixed username/role | Remove from normal web application; any retention purge is separately controlled |
| High | AnnualBalances(year) query has no year WHERE (:431) | SQL-side year filter with regression tests |
| High | CustomerService.MonthlyBilling update statements scoped by account without year | Account/period-specific immutable posting; reconciliation of affected historical records |
| Medium | DatabaseHelper.RemoveAsync fetches then updates rather than deleting | Explicit archive/delete commands; protect referenced records |
| Medium | CreateGeneralList returns false when no annual customers even after other billing writes | Structured run results by cycle; transactional job completion state |
| Medium | InvoiceGenerator sets each item's total to overall total; Clear removes grid but not backing list | Server line/header calculation; single frontend model |
| Medium | Payment stores statement BillYear=0, paidtoday amount=0 for invoice collection | Define canonical receipt/allocation; reconcile legacy reports without double counting |
| Medium | MpesaService.SoftDeleteMessage copies then deletes in separate operations | Atomic archive/review status and retained raw evidence |
| Medium | MpesaApiSettings builds URL from config object rather than BaseUrl and places secret in path | Typed integration request and secret handling; verify upstream contract |
| Medium | Schema upgrades execute during DI registration, catch errors and continue | Versioned checksummed scripts, dedicated deployment identity, fail on migration failure |
| Performance | Full-table fetch then LINQ filters; per-customer balance queries; CAST(date) predicates | Parameterized SQL filtering/paging, set-based balance queries and date ranges; inspect real execution plans |

These are static findings; affected production rows and severities must be measured against an isolated restored database. Existing anomalies are preserved as evidence until a business-approved adjustment is posted.

## 6. Target architecture

Use a modular monolith with separate API and Worker processes and shared application/domain code. A separately supervised Worker avoids dependence on web traffic, logged-in users or browser tabs. All persistence uses Dapper; no EF packages, DbContext, EF migrations or EF-backed Identity stores.

```text
Angular + Tailwind
       | HTTPS / same-origin authenticated API
CristoreServicesManagement.Api
       | application commands / queries / authorization
Application + Domain
       | explicit transactions and parameterized Dapper
SQL Server 2014  <---- CristoreServicesManagement.Worker
                       Hosted Services: schedules/outbox/inbox/delivery/maintenance
                                      | typed provider adapters
                               SMS / WhatsApp / M-Pesa services
```

Approved application workspace: `D:\project\ServicesProjects\sqlserver\UniversalServicesV3` (this folder). Create the new application here. The original desktop repository `D:\project\ServicesProjects\sqlserver\UniversalServices` remains read-only. This plan is maintained in the new application workspace. Solution projects: Api, Worker, Application, Domain, Infrastructure.SqlServer, Integrations, Contracts and corresponding tests; Angular application in `frontend`; versioned SQL in `database`; documentation in `docs`.

Angular feature routes: dashboard, customers, estates, catalogue, billing, invoices/deliveries, payments/reconciliation, expenses, communications, tasks, reports, administration. Tailwind design system supplies accessible forms, table filters, dialogs, status labels, empty/loading/error states and responsive layouts. Customer detail combines profile, account statement, receipts, notes, tasks and communication history. Operators see a due-work queue and actionable exceptions. Campaign screens show preview, exclusions and progress; closing a tab does not cancel work.

ASP.NET Core Web API on .NET 10 provides command DTOs, validation, permission policies, RFC-style problem responses, pagination, OpenAPI, request IDs and audit records. Never accept actor/role/tenant authority from posted DTOs. Use same-origin secure HttpOnly cookie authentication with CSRF protection for the SPA, or a confirmed external OIDC identity system; avoid long-lived tokens in browser storage. Persist local identities through custom Dapper stores when local login is required. Reset or controlled hash-upgrade legacy passwords; never expose decrypted credentials. Add lockout/rate limiting, session expiry, disabled-user enforcement and administrative audit.

Permissions: customers.read/write, billing.preview/post/adjust, payments.read/post/reverse/reconcile, expenses.read/write, campaigns.draft/send/cancel/retry, tasks.manage, reports.read/export, integrations.manage and users.manage. Confirm estate access restrictions with stakeholders; source does not establish a multi-tenant model. Apply object-level checks in API and queries. Secrets live in server secret configuration; database accounts use least privilege. Migration identity is separate from runtime identity. No runtime DDL.

## 7. Target database and migration strategy

Logical entities: Company, Estate, Service, Customer, CustomerContact, BillingAgreement/RateHistory, BillingRun, Charge, Invoice/InvoiceLine, Delivery/DeliveryLine, Payment, PaymentAllocation, Adjustment/Reversal, ExternalPayment, InboundEvent, Note, FollowUpTask, ReminderRule, ScheduleOccurrence, Campaign, CampaignRecipient, Notification, NotificationAttempt, DeliveryEvent, JobRun, WorkerHeartbeat, AuditEvent and LegacyMap.

Use decimal amounts with approved scale/currency, date for business dates, datetime2 UTC for instants, nvarchar for user/message text, rowversion for optimistic concurrency, foreign keys and explicit status constraints. Retain account numbers as external business identifiers; internal keys do not replace historical references. Choose amount precision after profiling existing amounts; do not round during import silently.

Normalize monthly/quarterly/half-year/year payment columns into dated charge and allocation rows. Preserve the original period tables unchanged in a legacy archive/staging database. Synthetic pre-start monthly amounts must be classified as historical adjustments, not cash receipts. Statement rows, invoicehistory, balance columns and paidtoday are overlapping representations: never import every table as independent money movements. Define precedence and a source-to-canonical mapping for each row type after reconciliation.

### Database dependencies to obtain

Referenced procedures: sp_FlagQuarterlyPay, sp_FlagSemiPay, sp_CustomerGetQuarterBalance, sp_CustomerGetSemiBalance and sp_PnL. Referenced reporting objects include invoicehistory, pnl, invoice_summary/items, delivery_summary and customer_statement. Inventory actual definitions, triggers, defaults, computed columns, indexes, collations, permissions, database version/compatibility, linked servers, SQL Agent/Windows scheduled tasks and external writers. A source search cannot prove that deployed scheduled jobs do not exist.

### Migration sequence and gates

1. Obtain sanitized schema export plus representative restored database, volume distributions and integration inventory. Do not connect this planning exercise to production automatically.
2. Profile duplicate accounts/transaction numbers/codes, missing estates, invalid dates/phones, negative credits, nulls, receipt truncation, yearly discrepancies and orphan invoice items. Capture row counts and totals by customer/year/payment mode.
3. Freeze a source snapshot and build staging/LegacyMap with source table/key, import batch, original values and transformation version. Extract via read-only access. Each import is resumable/idempotent with a unique source identity.
4. Create target with ordered SQL Server 2014-compatible scripts and migration journal/checksums. Expand before data migration; no automatic destructive contraction.
5. Migrate master data, identities and permissions, then financial records with deduplication/reconciliation, then communication history and configuration references. Treat IsSent as legacy recorded state, not verified delivery. Never automatically replay legacy queues: review/deduplicate them first.
6. Prove per-account opening + charges + adjustments − payments = closing balance; invoice header = lines; receipt = allocations + unallocated credit. Reconcile paidtoday versus invoicepayment without counting the zero-amount linkage row as cash. Record every exception and approved adjustment.
7. Rehearse full migration and restore, then run shadow read/report comparisons. Use one financial writer per domain during transition. Prefer a short write freeze and final delta over unsupported dual writing. Pause legacy message dispatch before enabling new workers.
8. Cut over after finance reconciliation, user acceptance, security and restore tests. Snapshot old database and retain old application read-only. If writes have begun in the target, rollback requires an approved export/reconciliation of new transactions; simply restoring the old backup would lose them. Preserve all new payment/message IDs and delivery evidence.

SQL Server 2014 compatibility is mandatory. Avoid JSON SQL functions, STRING_AGG, CREATE OR ALTER, temporal tables and newer-only syntax. Use scripts with IF checks, SQL-side paging and supported locking primitives. Index candidates: Customer(account), ExternalPayment(provider, externalId), Charge(customer,dueDate,status), PaymentAllocation(paymentId/chargeId), Notification(status,nextAttemptUtc), InboundEvent(provider,eventId), ScheduleOccurrence(ruleId,occurrenceUtc), and reporting customer/business-date combinations. Final index keys/includes depend on measured plans and existing data.

SQL Server 2014 lifecycle/support and .NET driver interoperability are separate questions: validate the selected Microsoft.Data.SqlClient version against the actual server patch level, OS, TLS and certificate configuration before committing the package baseline. Do not promise current driver support solely because T-SQL works. SQL Server 2014 extended support ended in July 2024; confirm existing patch/ESU arrangements while retaining the requested target. Source: https://learn.microsoft.com/lifecycle/products/sql-server-2014 .

## 8. Persistent Hosted Services and automation

The Worker is a .NET 10 Generic Host using BackgroundService. Each iteration creates a dependency scope, uses cancellation and bounded batches, and records heartbeat/run metrics. Deploy under a service supervisor with automatic restart; API recycling must not stop the worker. Official lifecycle guidance: https://learn.microsoft.com/aspnet/core/fundamentals/host/hosted-services?view=aspnetcore-10.0 .

### Durable records and ownership

Schedule: type, subject, rule/version, business timezone, recurrence, next due, enabled and concurrency version. Occurrence: unique rule/version/occurrence instant with status. Notification: ID, channel, customer/destination, template version/rendered content, business event/idempotency key, due UTC, priority, provider, state, attempts, next attempt, lease owner/token/expiry and provider message ID. Attempt: start/end, request correlation, normalized response/error and retry classification. DeliveryEvent: unique provider event ID/raw redacted payload and timestamps. JobRun/heartbeat provide operational status. Financial events enqueue notification in the same SQL transaction as posting.

Scheduler claims due occurrences transactionally and creates jobs with uniqueness protection. Queue consumers use a SQL Server 2014-compatible atomic claim, for example UPDATE over an ordered TOP batch selected using UPDLOCK/READPAST with OUTPUT, backed by a ready-work index. Verify behavior against actual isolation/RCSI settings. Commit the claim before external HTTP; do not hold database locks across provider calls. Reclaim expired leases with fencing tokens; only the current lease owner may update results. Long operations renew leases. A unique business event/recipient/channel key suppresses duplicate enqueue.

States: Draft/Scheduled → Ready → Leased → Accepted → Delivered; retryable failure → RetryDue; permanent failure or exhausted attempts → DeadLetter; suppressed/cancelled are explicit terminal states. Provider acceptance is not delivery. Out-of-order callbacks must not regress terminal status. Validate webhook authenticity, deduplicate events and reconcile polling when supported.

External side effects cannot be made exactly-once by a SQL transaction alone. Use provider idempotency where available. On timeout after submission, mark outcome unknown and query provider status before retrying. If provider offers neither idempotency nor lookup, surface duplicate-send risk to operators and constrain automatic retry. Suggested configurable retries: 1, 5, 15, 60 minutes then several hours, with jitter, Retry-After support, max attempts and age; validate provider contract before setting production defaults. Invalid destination/credentials/template should not use the same retry policy as temporary network errors.

### Automation behavior

| Worker | Behavior | Stop/suppression rules |
|---|---|---|
| Billing scheduler | Generate approved recurring charges once per account/period | Disabled agreement, already posted occurrence, closed account; exceptions visible |
| Reminder scheduler | Upcoming/overdue reminder rules with quiet hours and daily caps | Recheck balance and consent at dispatch; suppress paid/closed/resolved item |
| Follow-up scheduler | Persist assignment, due date, recurrence, escalation and completion | Completion/cancellation invalidates pending occurrences; reopening audited |
| Notification dispatcher | Sends WhatsApp/SMS, receipt and campaign jobs | Rate limits by provider, explicit consent/channel checks and cancellation |
| Delivery reconciler | Verify callbacks/poll status, update final state | Retain unknown outcomes; no invented delivered status |
| Inbound processor | Persist raw event before parse; parse M-Pesa into normalized external payment | Sender-name filter alone is not authentication; duplicates and malformed messages reviewed |
| Maintenance/monitoring | Recover expired leases; retain history per policy; alert on backlog and stale heartbeat | No business-record truncation; deletion policy separate |

Follow-up UX: create note on customer/payment/invoice, assign an owner, set due date, record outcome, complete/reopen and view chronological audit. Notes and tasks have separate permissions and no arbitrary executable template content. Notification rules reference real task/customer state, not a browser timer. Scheduled timezone defaults can be Africa/Nairobi but are persisted explicitly; store UTC instants and test calendar transitions.

Monitoring dashboard: oldest due job, ready/retry/dead-letter counts, accepted versus delivered, provider latency/errors, missing callbacks, worker heartbeat, last successful schedule scan, lease recoveries and reconciliation exceptions. Operators may retry only authorized safe jobs with a reason; retries append attempts. Alerts must use an operational path that can still work when the primary message provider fails.

## 9. Reporting strategy

Existing reporting has two engines: Telerik reports fed object collections through Preview/PreviewLandScape, and FastReport FRX with database connections/queries. FRX files include MySQL connections and old monthly names (jan/feb/deci), while repositories use SQL Server and January/February/December; HalfYearlyBalances also has an MSSQL connection. ReportViewerPlain rewrites connection strings but that does not convert SQL dialect or schemas. Validate before labeling a template usable.

Catalogue to retain: invoice, customer statement, monthly balances with/without monthly columns, quarterly and half-year customer detail, quarterly/half-year/year balances, paid-by-date, M-Pesa detail and profit report. `sp_PnL` populates/feeds pnl through an external procedure; its concurrency semantics are unknown. Replace shared mutable report scratch data with parameterized read queries or per-run snapshots.

All report data must originate from Dapper application queries. Renderer consumes DTOs; it must not open an independent report-engine database connection. Select a server-compatible PDF renderer after a licensing/output spike. Reuse layout requirements and approved sample totals rather than blindly migrating FRX. Provide accessible web grids, CSV/XLSX with spreadsheet formula-injection handling, and PDFs with consistent date range/account/estate/road/cycle filters. Financial reports include as-of date and reconciled opening/closing totals. Large exports become authorized background jobs with expiring download links.

## 10. Historical proposed roadmap (current sequence is docs/RECOMMENDED_PHASES.md)

Each module includes schema/scripts, Dapper access, API authorization/validation, Angular/Tailwind UI, audit, necessary worker behavior, automated tests and acceptance evidence before the next module is considered complete. The current instruction authorizes discovery and foundation work in UniversalServicesV3. Desktop edits and production writes remain outside scope. Foundation work may proceed while database evidence is collected; financial migration and posting wait for schema and reconciliation approval.

| Stage | Deliverable | Completion gate |
|---|---|---|
| 0 — evidence closure | Full schema/procedure/job inventory, report samples, provider contracts, approved financial examples, complete screen ledger | Known unknowns assigned; source-to-target mapping and discrepancy policy signed off |
| 1 — foundation and identity | Separate workspace, pinned toolchain, API/Worker skeleton, SQL migrations, Dapper stores, login/permissions, CI and audit | SQL Server 2014 connection/TLS spike; disabled-user/access tests; worker independent of login |
| 2 — masters and customers | Company, estates, catalogue, contacts/customer workspace, safe counters and opening entries | Concurrent create/edit tests; validated import; account IDs preserved |
| 3 — recurring billing/ledger | Effective-dated agreement, charge generation, balances and corrections | 1/3/6/12 cycles, start dates, 2023 history and opening balances reconcile; rerun produces no duplicates |
| 4 — invoices/deliveries/collections | Draft/post invoice, delivery links, payment allocation/unallocated credit/reversal | Header/line/payment invariants and concurrent payment tests; receipt generation |
| 5 — M-Pesa | Durable ingestion, matching queue, reviewed posting and integration diagnostics | Duplicate callback/restart/concurrent posting tests; ambiguous payments stay unposted |
| 6 — expenses and core reports | Category/expense flow, statements/cashbook/balances, invoice exports | All reports reconcile to ledger; permissions and export security |
| 7 — messaging | Persistent outbox, providers, templates, import/campaigns, callbacks, retries and monitor | Correct consent/channel, no false delivered status, timeout ambiguity and restart tests; provider sandbox proof |
| 8 — notes/follow-ups/reminders | Customer timeline/tasks, schedules, escalation and suppression | Runs with no logged-in user; completion/payment suppresses stale reminders; audit retained |
| 9 — cutover | Migration rehearsals, UAT, performance, deployment/restore/runbooks and training | Finance reconciliation, restore demonstration, queue ownership switch and rollback rehearsal |

Receipt notifications created in earlier modules remain pending until dispatch is configured and approved; do not send test notifications to imported production recipients. Use simulated adapters for end-to-end module tests until provider sandbox credentials and test recipients are available. Scope/time estimates should follow data-volume and dependency discovery, not arbitrary dates.

## 11. Historical validation scenarios (owner manual acceptance now governs)

Financial characterization: approved fixtures for all payment cycles, partial/excess payments, credits, inactive accounts, changing charges, start-month/year rollover, backdated/as-of queries, 2023 exceptions, missing balance rows and opening balances. Compare historical outputs and record deliberate corrections separately from parity.

Dapper integration tests run on actual SQL Server 2014 or an isolated instance of that version, not SQLite/newer-only SQL. Verify transactions, constraints, deadlocks/timeouts, uniqueness, null/date/string handling, migrations from clean and existing schema, and script journal behavior. Test real driver/TLS configuration. Concurrency tests cover counters, repeated invoice POST, repeated M-Pesa callback, two workers claiming the same queue and two users allocating the same payment.

Messaging tests cover consent per channel, duplicates across customer/import sources, recipient changes after scheduling, invalid numbers, opt-out before dispatch, encoding/segments, unknown template fields, API rejected/accepted/delivered distinctions, callback replay/order, HTTP 429/5xx, invalid credentials, timeout after provider accepted, process crash before/after submit, lease expiry, cancellation, resume and dead-letter requeue. Verify source defects explicitly: failed send never marked sent; gateway campaign never uses WhatsApp consent as SMS consent; one campaign cannot truncate another.

Automation tests use a controlled clock for recurrence, misfires after downtime, duplicate scheduler scans, task completion, customer payment before reminder, quiet hours and escalation. Stop API and log all users out while the independent worker processes a test job. Kill/restart worker mid-batch and prove eventual correct outcomes without duplicate financial posting.

API/security tests cover unauthenticated/forbidden requests, record scope, forged actor fields, CSRF, XSS in notes/templates, SQL injection in filters/sorts, secure cookies, password reset/lockout, log/secret redaction, file import size/type limits and webhook authenticity. Browser end-to-end tests cover create customer → bill → record payment → reconcile statement → queue receipt → provider simulation → delivery history, plus campaign and follow-up journeys. Include keyboard access and mobile layouts.

Performance baseline uses measured customer/payment/statement volumes and agreed concurrency. Capture query counts/plans, list paging, report duration, queue latency and provider throughput. Acceptance thresholds must be set from actual operating needs; current code does not establish them. Test backup restoration, rollback with new target transactions, alerting on worker death and provider outages, and database-unavailable recovery.

## 12. Decisions and missing evidence before implementation

The plan is ready for review, but production parity is not certified. Stage 0 must obtain: full database schema and five procedure definitions; deployment jobs/external writers; representative report outputs; confirmed current SMS endpoint/vendor and gateway topology; actual WhatsApp provider/account/callback contract; business-approved examples for annual/semiannual charging and historical corrections; overpayment/reversal/start-date rules; note ownership/escalation policy; estate access boundaries; report renderer licensing; deployment OS/service supervision and backup objectives.

Keep the desktop reference read-only. Use the existing UniversalServicesV3 workspace. Collect database evidence while establishing the foundation, then validate login/permissions and estates → customers → opening balances before billing or payments. Financial migration and posting require schema and reconciliation rules to be understood and approved.

## 13. Current execution scope and first milestone

Instruction adopted on 18 December 2026:

1. Use this UniversalServicesV3 folder for all new application files. Do not modify or execute the desktop reference.
2. Obtain a complete schema export and anonymized backup, including procedure/view/trigger definitions and a separate SQL Agent job export. Capture external scheduled tasks and writers too. A user database backup alone does not contain server-level SQL Agent jobs.
3. Establish a .NET 10 API, independent Worker, shared Application/Domain projects, Dapper persistence, versioned SQL scripts and Angular/Tailwind frontend. Retain SQL Server 2014 compatibility and exclude ApiWap.
4. Complete login and server-enforced permissions, then estates, customers and audited opening-balance viewing. Validate before starting billing or payments.

**First milestone:** a user can log in, create an estate, register a customer and view an audited opening balance against an isolated test database.

Keep the new test database separate from the legacy evidence restore. Provisional opening-balance examples use synthetic test inputs with explicit provenance; they do not establish legacy financial rules or authorize migration/posting. No financial import, billing generation, receipt allocation, payment posting or external dispatch is enabled in this milestone.

See `docs/database-discovery.md` for evidence handover and `docs/foundation-design.md` for the proposed milestone design. Schema/job evidence and a deidentified backup of the user-identified universal database have now been obtained and restore-verified. The first milestone has been locally validated against SQL Server 2014. See docs/database-findings.md and docs/validation.md; business reconciliation and deployment gates remain open.

## 14. Execution update — 18 December 2026

The earlier database-evidence limitations describe the original desktop-source review. They are now superseded by local discovery of universal: 51 tables, 11 procedure bodies (including all five previously missing), 3 views, zero foreign keys/user triggers, and 7 server SQL Agent jobs. A consistent COPY_ONLY snapshot, raw schema/job exports and a freshly populated deidentified checksum backup have been obtained. The deidentified backup was restored and CHECKDB/table counts/financial aggregates verified. Details and confidentiality limits are in docs/database-findings.md; raw artifacts are deliberately excluded from Git.

The .NET 10 API, independent Worker, Application/Domain/Contracts, Dapper persistence, explicit checksummed SQL scripts and Angular/Tailwind frontend exist in this workspace. Login/CSRF/server permissions, estates, customer registration and synthetic immutable audited openings passed the local SQL Server 2014 and browser milestone checks. ApiWap has not been implemented. The desktop repository is unchanged.

Stage 0 remains partially open: orphaned rows and procedure defects require approved reconciliation rules; credit-invoice evidence is empty in this snapshot; scheduled-job relevance and external writers need operations review. The first milestone is locally validated, but financial migration, billing, payments and external dispatch remain disabled. Deployment requires patched .NET/SQL Server TLS configuration and a restricted runtime identity. See docs/validation.md.

## 15. Approved web-schema deployment in universal

After diagnosing and fixing the frontend login failure (plain ng serve lacked HTTPS/proxy defaults), the user explicitly selected adding the new app schema alongside the legacy dbo tables and using secure web accounts. Development now connects to local universal through appsettings.Development.json. The additive script in database/universal was applied with its own app.SchemaJournal; a secure web administrator was bootstrapped without importing desktop credentials. No legacy dbo data, stored procedures or jobs were changed, and all 51 legacy table counts remained unchanged. No test masters/openings were copied.

This is not a financial cutover: billing, payments, financial migration and outbound dispatch remain disabled. Integration/business-write tests continue to use CristoreServicesManagement_Test. Focused frontend/Swagger login checks were performed against universal without creating business records. See docs/validation.md and docs/local-development.md for current startup instructions and superseding configuration details.


