# M-Pesa automation — Part 2 (payment intake) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** M-Pesa (callback and pull), Family Bank and Equity Bank payments arrive by themselves, through a secret link per
company, and are written once into that company's `mpesa_details`, with every outcome in the automation log.

**Architecture:** Public endpoints under `/api/pay/{code}/{secret}/…` resolve the company by code, verify the secret
against a hash in that company's database, and store the raw payment in `dbo.payment_inbox`. A background service in the
API (same shape as `SmsReminderDispatcher`) drains each company's inbox into `mpesa_details`; the existing unique index on
`transaction_number` makes duplicates harmless. A second background service pulls from Safaricom for companies with pull
on. A Domain class parses all payload shapes into one `IncomingPayment`.

**Tech Stack:** .NET 10 minimal API, Dapper, SQL Server 2014; xUnit internal SQL tests (isolated databases); Angular 22
zoneless signals, Tailwind 4, Syncfusion grid.

**Spec:** `docs/superpowers/specs/2026-12-24-payment-intake-design.md` (Part 2 of `2026-12-24-mpesa-automation-design.md`).

## Global Constraints

- One additive migration: `database/universal/023_payment_intake.sql`; register it in `tests/CristoreServicesManagement.Tests/IsolatedTenantDatabases.cs` after 022. Never edit 001–022.
- SQL Server 2014; every DDL guarded (`COL_LENGTH`, `OBJECT_ID`, `sys.indexes`) so replay is safe; grants to `app_runtime` inside `IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL`.
- Public path never contains "mpesa", "safaricom", "sql", "exe", "cmd" or "query".
- Unknown company code, inactive company, missing link hash or wrong secret → **404** with an empty body; nothing stored; no timing difference between "no company" and "wrong secret" beyond the hash compare (`CryptographicOperations.FixedTimeEquals`).
- Only SHA-256 hashes of link secrets and Equity tokens are stored; Equity password stored with `IPasswordHasher<…>` (as user passwords). Secrets, keys, tokens and full links are never logged.
- Masked/hashed MSISDN (contains `*`, non-digits, or is not a Kenyan mobile) → `tel` NULL. Real numbers stored as SMS rows store them: local `0` + 9 digits (e.g. `0712345678`).
- `mpesa_details` row from the API: `FromApi = 1`, `status = 0`, `Ho` = shortcode/till/biller code, `BillRefNumber` = account typed (trimmed, max 50, NULL when blank), `customer_name` = First Middle Last joined by single spaces (max 200), `entry_date` = EAT business date, `transaction_date` `yyyy-MM-dd` and `transaction_time` `HH:mm:ss` from the payment time (EAT), `full_message` = '', `username` = 'api', `ProcessingDate` = EAT date.
- Automation log: kinds `intake` and `pull` added to `AutomationKinds` and to the log filter whitelist; status `done` (stored), `skipped` (duplicate, message "Already recorded"), `failed` (after 5 attempts, or pull error).
- Times stored UTC, shown in EAT (`BusinessTime`). Test phone numbers synthetic. Keep `appsettings.Development.json` out of commits; stage with `git -c core.autocrlf=true add`.
- Backend tests: `bash <scratch>/t.sh <Filter>`; must print `leftover=0`. Frontend: strict `tsc` then `npm run build -- --configuration development`.

## Review Focus

1. A payment posted to company A's link carrying company B's secret (or B's shortcode) → 404 / stored only in A's database, never B's. Test in Task 3.
2. Same M-Pesa code arrives by callback, then pull, then a re-post → exactly one `mpesa_details` row; later arrivals logged `skipped`. Test in Task 4.
3. Malformed body (not JSON, missing TransID, amount "abc" or ≤ 0) → 400 for the caller, nothing in the inbox, no 500. Test in Task 3.
4. Processor crashes mid-run or the database is briefly unavailable → inbox row stays `pending` with attempts+1 and is retried; after 5 attempts `failed`, never silently lost. Test in Task 4.
5. Equity token expired, from another company, or reused after "New links" → 401. Test in Task 5.

---

### Task 1: Migration 023

**Files:** Create `database/universal/023_payment_intake.sql`; modify `tests/CristoreServicesManagement.Tests/IsolatedTenantDatabases.cs`; test `tests/CristoreServicesManagement.Tests/PaymentIntakeMigrationTests.cs`.

**Produces (schema):**
- `mpesa_details`: `Ho varchar(50) NULL`, `FromApi bit NOT NULL CONSTRAINT DF_mpesa_details_FromApi DEFAULT 0`, `ProcessingDate date NULL`, `BillRefNumber nvarchar(50) NULL` — each only when missing (KijaniWaste already has the first three).
- `tblMpesaApiAuth`: `IsPaybill bit NOT NULL DEFAULT 1`, `TillNumber varchar(20) NULL`, `PullEnabled bit NOT NULL DEFAULT 0`.
- `company_details.PaymentLinkHash varbinary(32) NULL`.
- `dbo.equity_api_auth(id int IDENTITY PK, username nvarchar(60) NOT NULL, passwordhash nvarchar(400) NOT NULL, billercode varchar(20) NULL, tokenhash varbinary(32) NULL, tokenexpiresutc datetime2 NULL)` — one row per company.
- `dbo.payment_inbox(id int IDENTITY PK, source varchar(10) NOT NULL CHECK (source IN ('c2b','pull','family','equity')), transactionid varchar(40) NOT NULL, shortcode varchar(50) NULL, payload nvarchar(max) NOT NULL, status varchar(10) NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','done','duplicate','failed')), attempts tinyint NOT NULL DEFAULT 0, receivedutc datetime2 NOT NULL, processedutc datetime2 NULL, error nvarchar(400) NULL)`, unique `UX_payment_inbox_source_tx (source, transactionid)`, index `IX_payment_inbox_pending (status, id)`.
- Grants: SELECT/INSERT/UPDATE on `payment_inbox`, `equity_api_auth`; INSERT on `mpesa_details` (check existing grants first; add only what is missing).

- [ ] **Step 1:** Test `Migration023AddsIntakeSchemaAndReplaysCleanly`: on TenantA assert every column/table above exists (`COL_LENGTH`/`OBJECT_ID` not null), `payment_inbox` rejects a second (`c2b`,`X1`) insert (SqlException 2627/2601), then run the script text a second time with no error.
- [ ] **Step 2:** Run `bash <scratch>/t.sh PaymentIntakeMigration` → FAIL (columns missing).
- [ ] **Step 3:** Write the migration; register it.
- [ ] **Step 4:** Run → PASS, `leftover=0`.
- [ ] **Step 5:** Commit `feat(intake): migration 023 payment inbox, link hash, Equity auth`.

### Task 2: Payload rules (Domain)

**Files:** Create `src/CristoreServicesManagement.Domain/PaymentIntakeRules.cs`; test `tests/CristoreServicesManagement.Tests/PaymentIntakeRulesTests.cs`.

**Produces:**
- `public sealed record IncomingPayment(string Source, string TransactionId, string? ShortCode, decimal Amount, DateTime PaidAtEat, string? Name, string? Phone, string? BillRef);`
- `public static class PaymentSources { C2b = "c2b", Pull = "pull", Family = "family", Equity = "equity" }`
- `PaymentIntakeRules.FromC2b(string json, string source) : IncomingPayment` — fields `TransID, TransTime (yyyyMMddHHmmss, EAT), TransAmount, BusinessShortCode, BillRefNumber, MSISDN, FirstName, MiddleName, LastName` (case-insensitive).
- `PaymentIntakeRules.FromEquity(string json) : IncomingPayment` — `bankreference` → TransactionId, `billAmount`, `billNumber` → BillRef, `phonenumber`, `debitcustname` → Name, `billerCode` → ShortCode, `transactionDate` (accept `yyyy-MM-dd HH:mm:ss`, `yyyyMMddHHmmss`, ISO; else now in EAT).
- `PaymentIntakeRules.FromPull(string transactionId, DateTime trxDate, string? msisdn, string? billReference, string amount, string shortCode) : IncomingPayment` — source `pull`, Name NULL.
- `PaymentIntakeRules.RealPhone(string? msisdn) : string?` — `0` + 9 digits, or NULL when masked/invalid.
- `PaymentIntakeRules.NewSecret() : string` (32 random bytes, base64url, 43 chars), `Hash(string secret) : byte[]` (SHA-256 UTF-8), `Matches(byte[]? stored, string secret) : bool` (fixed-time).
- All parse methods throw `ArgumentException` with a short message when the transaction id is blank, longer than 40, or the amount is not a positive number.

- [ ] **Step 1:** Tests: C2B sample (`TransID "TST1A2B3C4"`, `TransAmount "1500.00"`, `TransTime "20261224093015"`, names `"JANE" "" "DOE"`) → Amount 1500m, PaidAtEat 2026-12-24 09:30:15, Name "JANE DOE"; `RealPhone("254712345678")=="0712345678"`, `RealPhone("2547****678")`, `RealPhone("a3f9…64 hex")`, `RealPhone(null)` → null; blank TransID / `"abc"` / `"0"` amount → ArgumentException; Equity sample maps `bankreference`; `Matches(Hash(s), s)` true, `Matches(Hash(s), s+"x")` and `Matches(null, s)` false; `NewSecret()` length 43 and two calls differ.
- [ ] **Step 2:** Run `t.sh PaymentIntakeRules` → FAIL (type missing).
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(intake): payment payload rules`.

### Task 3: Public C2B and Family endpoints + inbox

**Files:** Create `src/CristoreServicesManagement.Application/IPaymentIntake.cs`, `src/CristoreServicesManagement.Infrastructure.SqlServer/SqlPaymentIntakeStore.cs`, `src/CristoreServicesManagement.Api/Payments/PaymentEndpoints.cs`; modify `Program.cs` (DI, `app.MapPaymentEndpoints()`, rate limit policy `"payment-intake"`: 600/min per remote IP); test `tests/CristoreServicesManagement.Tests/PaymentIntakeEndpointTests.cs`.

**Produces:**
- `IPaymentIntakeStore.LinkMatches(string secret, CancellationToken) : Task<bool>` (reads `company_details.PaymentLinkHash`).
- `IPaymentIntakeStore.Receive(IncomingPayment p, string payloadJson, CancellationToken) : Task<bool>` — inserts into `payment_inbox`; returns false (no error) when (source, transactionid) already exists.
- `IPaymentInboxSignal { void Signal(); }` in `IPaymentIntake.cs`, registered in this task as a no-op singleton; Task 4 replaces the registration with `PaymentInboxQueue`.
- `PaymentEndpoints.MapPaymentEndpoints(this WebApplication app)` — group `/api/pay/{code}/{secret}`, anonymous, rate-limited; a group filter resolves the tenant with `ITenantContextResolver.ResolveByCodeAsync` (any failure → 404) then `LinkMatches` (false → 404).
- `POST c2b/validate` → `200 {"ResultCode":0,"ResultDesc":"Accepted"}` without storing.
- `POST c2b/confirm`, `POST family/notify` → parse (`FromC2b` with source `c2b` / `family`), `Receive`, then call `IPaymentInboxSignal.Signal()`, answer `200 {"ResultCode":0,"ResultDesc":"Accepted"}`. Parse error → 400 `{"ResultCode":1,"ResultDesc":"Rejected"}`.

- [ ] **Step 1:** Tests (set TenantA/TenantB link hashes directly with SQL in setup): valid confirm → 200 and one TenantA inbox row with source `c2b`; same post again → 200, still one row; TenantA code with TenantB's secret → 404, no row in either database; unknown code → 404; company with NULL hash → 404; body `not json` / missing TransID / amount `"abc"` → 400, no row; validate → 200 and no row; family notify → row with source `family`.
- [ ] **Step 2:** Run `t.sh PaymentIntakeEndpoint` → FAIL (404 on every route).
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run → PASS; also `t.sh "TenantAuthorization|ApiDocs"` stays green (anonymous routes must not weaken other routes).
- [ ] **Step 5:** Commit `feat(intake): per-company C2B and Family Bank endpoints with inbox`.

### Task 4: Inbox processor

**Files:** Create `src/CristoreServicesManagement.Api/Payments/PaymentInboxQueue.cs` (`PaymentInboxQueue` + `PaymentInboxDispatcher : BackgroundService`, poll 15 s, signal wakes early — copy `SmsReminderQueue` shape); extend `SqlPaymentIntakeStore` with processing; modify `Automation.cs` (`AutomationKinds.Intake = "intake"`, `Pull = "pull"`) and `SqlAutomationStore.Kinds`; test `tests/CristoreServicesManagement.Tests/PaymentInboxProcessingTests.cs`.

**Produces:**
- `IPaymentIntakeStore.ProcessPending(int max, CancellationToken) : Task<int>` — takes up to `max` `pending` rows (`READPAST, UPDLOCK, ROWLOCK`), for each in its own transaction: insert `mpesa_details` (values per Global Constraints); on 2627/2601 → status `duplicate` + log `skipped` "Already recorded"; success → `done` + log `done` "KSh {amount} from {name or phone or 'unknown'}" with reference = transaction id, phone = Phone, account = BillRef; other exception → attempts+1, error text (max 400), after 5 attempts `failed` + log `failed`. Returns rows handled.
- `PaymentInboxQueue : IPaymentInboxSignal` with `DrainTenant(Guid tenantId, CancellationToken) : Task<int>` (used by tests); registered as the `IPaymentInboxSignal` singleton in place of the Task 3 no-op.

- [ ] **Step 1:** Tests: confirm a payment then `DrainTenant` → one `mpesa_details` row with `FromApi=1`, `Ho` = shortcode, `BillRefNumber`, `tel` `0712345678`, `customer_name` "JANE DOE", `status=0`, and one `intake/done` log; the same code posted as `pull` → after drain still one `mpesa_details` row, inbox row `duplicate`, log `skipped`; a code already inserted as an SMS row (direct SQL) → `duplicate`; force a failure (inbox payload not parseable, set directly) → attempts 1 and `pending`; after 5 drains `failed` + one `failed` log; masked MSISDN → `tel` NULL; nothing is written to TenantB.
- [ ] **Step 2:** Run `t.sh PaymentInboxProcessing` → FAIL.
- [ ] **Step 3:** Implement; register dispatcher with `AddHostedService` next to `SmsReminderDispatcher` (same environment condition).
- [ ] **Step 4:** Run → PASS; `t.sh "AutomationLog|Mpesa"` green.
- [ ] **Step 5:** Commit `feat(intake): background inbox processing into mpesa_details`.

### Task 5: Equity Bank

**Files:** Extend `PaymentEndpoints.cs` and `SqlPaymentIntakeStore.cs`; test `tests/CristoreServicesManagement.Tests/EquityIntakeTests.cs`.

**Produces (under the same `/api/pay/{code}/{secret}` group):**
- `POST equity/auth/login/v1` body `{"username","password"}` → verify against `equity_api_auth` with `IPasswordHasher<EquityCredential>` (`public sealed record EquityCredential(string Username);` in `IPaymentIntake.cs`, hasher registered as a singleton like `PasswordHasher<UserRecord>`); success → new random token (`NewSecret()`), store its hash and `tokenexpiresutc = now + 60 min`, answer `{"token","refreshToken":"","expiresAt","tokenType":"Bearer"}`; failure → 401 `{"message":"Invalid username or password"}`. Rate limit shared with `"payment-intake"`.
- `POST equity/validation` (Bearer) body `{"billNumber","amount"}` → `{"customerName","billNumber","amount","description":"OK"}`; customerName = the customer whose `SystemAccountNo` or `IdNo` matches `SystemAccountRules.Match(billNumber)` / `NormalizeIdNo`, else "" (still `description "OK"`).
- `POST equity/notification` (Bearer) → `FromEquity`, `Receive`, `Signal`; new → `{"ResponseCode":"200","ResponseMessage":"SUCCESS"}`; already in inbox → same 200 with `"DUPLICATE TRANSACTION"`; parse error → 400 `{"ResponseCode":"400","ResponseMessage":"FAILED"}`.
- Token check: hash equals stored hash and not expired, else 401.
- `IPaymentIntakeStore.EquityLogin(string user, string password, CancellationToken) : Task<(string Token, DateTime ExpiresUtc)?>`, `EquityTokenValid(string token, CancellationToken) : Task<bool>`, `EquityCustomerName(string billNumber, CancellationToken) : Task<string>`.

- [ ] **Step 1:** Tests: wrong password → 401; login → token; validation with `K1` (customer numbered in setup via `M21`) returns that customer's name, with `ZZZ9` returns "" and 200; notification without token / with expired token (set `tokenexpiresutc` in the past) / with TenantB's token → 401; valid notification → inbox row `equity`, repeat → "DUPLICATE TRANSACTION"; after drain `mpesa_details.Ho` = billerCode.
- [ ] **Step 2:** Run `t.sh EquityIntake` → FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(intake): Equity Bank login, validation and notification`.

### Task 6: M-Pesa pull

**Files:** Create `src/CristoreServicesManagement.Infrastructure.SqlServer/SafaricomPullClient.cs` (`ISafaricomPullClient`, typed `HttpClient`), `src/CristoreServicesManagement.Api/Payments/PaymentPullService.cs` (`PaymentPull.RunTenant(Guid, CancellationToken)` + `BackgroundService`, every 5 min); test `tests/CristoreServicesManagement.Tests/PaymentPullTests.cs`.

**Produces:**
- `ISafaricomPullClient.Query(string baseUrl, string key, string secret, string shortCode, DateTime startEat, DateTime endEat, CancellationToken) : Task<IReadOnlyList<PullTransaction>>` — `GET {baseUrl}/oauth/v1/generate?grant_type=client_credentials` (Basic key:secret) then `POST {baseUrl}/pulltransactions/v1/query` `{"ShortCode","StartDate":"yyyy-MM-dd HH:mm:ss","EndDate","OffSetValue":"0"}`; flattens `Response` pages; `ResponseCode` ≠ "0" → empty list. `baseUrl` = `tblMpesaApiAuth.BaseUrl` or `https://api.safaricom.co.ke`. Key/secret unprotected with `IDesktopSecretProtector` as `SmsApiSender` does.
- `public sealed record PullTransaction(string TransactionId, DateTime TrxDate, string? Msisdn, string? BillReference, string Amount);`
- `RunTenant`: only when `PullEnabled = 1` and key+secret set; shortcode = `Shortcode ?? HoCode`; window = last 60 minutes EAT; each item → `FromPull` → `Receive` (source `pull`); one `pull` log per run: `done` "N new of M", or `failed` with the error message (no secrets).

- [ ] **Step 1:** Tests with a fake `HttpMessageHandler`: pull off → no HTTP call; pull on → two transactions become two inbox rows (`pull`), the second run with the same data adds none and logs "0 new of 2"; HTTP 500 / unreachable → one `pull/failed` log, no exception escapes; the fake asserts the Authorization header is Basic and the body ShortCode is `Shortcode` (falls back to `HoCode`).
- [ ] **Step 2:** Run `t.sh PaymentPull` → FAIL.
- [ ] **Step 3:** Implement; register client and service.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(intake): scheduled M-Pesa pull per company`.

### Task 7: Payment links settings API

**Files:** Modify `Automation.cs` contracts (or new `PaymentLinks.cs` in Contracts), `SqlPaymentIntakeStore.cs`, `Program.cs`; test `tests/CristoreServicesManagement.Tests/PaymentLinkSettingsTests.cs`.

**Produces:**
- `PaymentLinkSettingsView(bool IsPaybill, string? TillNumber, bool PullEnabled, bool LinkSet, string? EquityUsername, bool EquityPasswordSet, string? EquityBillerCode, string Version)`.
- `PaymentLinkSettingsUpdate(string? Version, bool IsPaybill, string? TillNumber, bool PullEnabled, string? EquityUsername, string? NewEquityPassword, string? EquityBillerCode)` — blank password keeps the stored one; username without any password → 400 "Enter the Equity password."; till number digits only, 5–10.
- `PaymentLinksCreated(string C2bValidate, string C2bConfirm, string FamilyNotify, string EquityBase)` — full absolute URLs built from the request's scheme/host + `/api/pay/{tenantCode}/{secret}/…`.
- `GET /api/settings/payment-links` (settings.read), `PUT /api/settings/payment-links` (settings.write, stale version → 409), `POST /api/settings/payment-links/new` (settings.write) → `PaymentLinksCreated`; replaces the hash (old links stop working at once) and clears any Equity token. Audits `PaymentLinksSettingsUpdated` / `PaymentLinksRegenerated` without secrets.
- Needs the `tblMpesaApiAuth` row: when missing, PUT → 400 "Save the M-Pesa API settings first."

- [ ] **Step 1:** Tests: GET shows `LinkSet=false`; POST new → links contain `/api/pay/tenant-a/` and a 43-char secret, and a confirm to that link → 200; second POST new → the first link now 404; PUT saves mode/till/pull and Equity user (password hashed: column ≠ plain text); stale version → 409; user without `settings.write` → 403 on PUT and POST; response bodies never include the stored hash.
- [ ] **Step 2:** Run `t.sh PaymentLinkSettings` → FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(intake): payment links settings and regeneration`.

### Task 8: UI — Payment links dialog and M-Pesa columns

**Files:** Backend: `MpesaPaymentView` gains trailing `bool FromApi = false, string? BillRef = null` and `SqlMpesaStore.Columns` selects them (`ISNULL(FromApi,0)`; guard is unnecessary after 023). Frontend: `frontend/src/app/core/api.ts` types; create `frontend/src/app/features/settings/payment-links-dialog.component.ts`; modify `settings.component.ts` (new "Payment links" card), `settings.service.ts`, `features/mpesa/mpesa-payments.component.ts` (columns "Source" = API/SMS, "Account typed"); test `tests/…/MpesaTests` existing file + one new test `ApiPaymentsShowSourceAndAccountTyped`.

- [ ] **Step 1:** Backend test: after an intake drain, `GET /api/mpesa/payments` item has `fromApi=true`, `billRef` set; an SMS row has `fromApi=false`. Run → FAIL; implement; run → PASS.
- [ ] **Step 2:** Dialog per spec sketch: mode radio Paybill / Buy Goods, Till no (shown for Buy Goods), Pull switch, Equity username/password/biller code, Save; "New links" button with a confirm ("Links already registered with Safaricom or the bank will stop working.") then shows the four URLs read-only with Copy buttons and the note "Shown once. Register these with Safaricom / the bank now." Modal rules from `docs/UI_RULES.md` (no outside-click dismiss, internal scroll).
- [ ] **Step 3:** Strict `tsc` and dev build pass.
- [ ] **Step 4:** Browser QA with stubbed API at 1366×768: card visible for settings.read; dialog opens, New links shows four URLs, Copy works, Close; M-Pesa grid shows the two new columns; no console errors; screenshots read.
- [ ] **Step 5:** Commit `feat(ui): payment links dialog; M-Pesa source and account columns`.

### Task 9: Handoff

**Files:** Create `docs/modules/M22-payment-intake-handoff.md`; modify `PROGRESS.md` (new "# Latest: M22", previous M21 renamed "# Previous:").

- [ ] **Step 1:** Handoff covers: migration 023 applies on Development API restart; how to generate links; what to register with Safaricom (confirmation + validation URLs, pull URL registration is done with Safaricom), Family and Equity; that the app must be on public HTTPS; manual test checklist (post a sample C2B body with curl to the dev link, see it on the M-Pesa screen and in the automation log, repeat → no duplicate).
- [ ] **Step 2:** Full suite `t.sh` → all green, `leftover=0`; record counts in the handoff.
- [ ] **Step 3:** Commit `docs(M22): payment intake handoff`.
