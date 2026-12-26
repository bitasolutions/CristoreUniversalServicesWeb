# Simulator Real Save Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Simulator only in Development; simulated payments can be saved for real (single or 5 random) with SMS redirected to a chosen number, followed live, and undone.
**Architecture:** Migration 027 table remembers SIM codes; ReceiptSql redirects by code; simulator gains QueueScenarios, Status, undo helpers; endpoints mapped only when Enabled.
**Spec:** `docs/superpowers/specs/2026-12-26-simulator-real-save-design.md`

## Global Constraints
- Copy: "Enter the number to send the SMS to." (missing/invalid smsTo, 400); undo reason "Simulated payment undone".
- Enabled = IsDevelopment() || (!IsProduction() && Simulator:Enabled=true). Tests set Simulator:Enabled=true via TenantApiHost default.
- Run reminders now keeps the allowlist; everything else needs Enabled only.

## Review Focus
1. A receipt for a simulated payment goes to the entered number, not the customer. Test `RealPaymentSmsGoesToEnteredNumber`.
2. A real (non-simulated) payment's receipt is unchanged. Same test, second payment.
3. With Simulator:Enabled=false every simulator endpoint is 404. Test `SimulatorOffMapsNothing`.
4. Undo reverses matched ones and deletes unmatched ones, and is idempotent. Test `UndoReversesAndDeletes`.
5. Missing smsTo is refused. Test `RealRunNeedsSmsNumber`.

### Task 1: Backend (migration 027, options, redirect, queue scenarios, status, undo)
**Produces:** `SimulatedPaymentInput(... , string? SmsTo = null)`; `ScenarioInput(..., string? SmsTo = null)`;
`ScenarioQueued(bool Paybill, IReadOnlyList<QueuedScenario> Items, string? Note)`, `QueuedScenario(string Case, string? Account, string? Name, decimal? Owed, SimulatedPaymentInput Input, string TransactionId)`;
`SimulatedPaymentStatus(string TransactionId, string Stage, string? Account, int? Year, int? Month, string? ReceiptStatus, string? ReceiptPhone, string? ReceiptError, string? LastLog)`;
`UndoResult(int Undone, IReadOnlyList<UndoFailure> Failed, int Pending)`, `UndoFailure(string TransactionId, string Reason)`.
Endpoints: GET /simulate/available; POST /simulate/real-run/scenarios; GET /simulate/real-run/status?ids=a,b; POST /simulate/real-run/undo.
- [ ] Tests (above + update AutomationSimulatorRunTests allowlist cases) → RED. - [ ] Implement. - [ ] GREEN + simulator/receipt suites. - [ ] Commit.

### Task 2: Screen, docs
- [ ] Menu item only when /available succeeds; random tab Preview / Save for real with Send SMS to, confirm, live status table; real tab Send SMS to; Undo button with result.
- [ ] tsc, build, stubbed QA + screenshot; full suite; handoff + PROGRESS; commit.
