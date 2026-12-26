# Simulator Random Scenarios Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** One press rehearses 5 payments for random customers (exact, more, less, another way, no match), nothing saved.
**Architecture:** `SqlAutomationSimulator.PreviewScenarios` picks customers read-only, builds 5 `SimulatedPaymentInput`s and calls the existing `PreviewPayment` for each. New admin endpoint; new first tab in the simulator.
**Tech Stack:** .NET 10, Dapper, SQL Server 2014; Angular 22 signals.
**Spec:** `docs/superpowers/specs/2026-12-26-simulator-random-scenarios-design.md`

## Global Constraints
- Cases (exact labels): "Exact", "More", "Less", "Another way", "No match". Extra = 500; no-owe default = 1000; no-match name "SIM UNKNOWN PAYER".
- Mode required: "paybill" | "buygoods", else 400 "Mode: paybill or buygoods.".
- No customers: 400 "No active customers with {year} billing to pick from."
- Admin only. Nothing persisted.

## Review Focus
1. The no-match phone must not belong to any customer (else it matches). Test `ScenariosNoMatchUsesUnknownPhone`.
2. Nothing is saved: payment_inbox, mpesa_details, regular payments, receipt queue unchanged. Test `ScenariosSaveNothing`.
3. Amounts: Exact = owed (or 1000), More = Exact+500, Less = floor(owed/2) ≥ 1. Test `ScenariosBuildExactMoreLess`.
4. Paybill cases 1–3 type the system account number; Another way types nothing. Same test.
5. Non-admin gets 403. Test `ScenariosAreAdminOnly`.

### Task 1: Backend
**Files:** Contracts/AutomationSimulator.cs, Application/IAutomationSimulator.cs, SqlAutomationSimulator.cs (+ partial `SqlAutomationSimulator.Scenarios.cs`), Program.cs; Test `tests/.../SimulatorScenarioTests.cs`.
**Produces:**
```csharp
public sealed record ScenarioInput(string? Mode, bool AsIfAutoMatch, bool AsIfReceipts);
public sealed record PaymentScenario(string Case, string? Account, string? Name, decimal? Owed, SimulatedPaymentInput Input, PaymentSimulation Result);
public sealed record ScenarioRun(bool Paybill, IReadOnlyList<PaymentScenario> Items, string? Note);
Task<ScenarioRun> PreviewScenarios(ScenarioInput input, CancellationToken ct);   // POST /api/automation/simulate/scenarios (admin)
```
- [ ] Write the 5 tests (seed own customers with unique system numbers/phones and current-year balance rows).
- [ ] Run → FAIL (404/compile). - [ ] Implement. - [ ] Run → PASS plus AutomationSimulator* tests. - [ ] Commit.

### Task 2: Screen and docs
**Files:** frontend api.ts, automation.service.ts (`previewScenarios(input)`), automation-simulator.component.ts; M26 handoff; PROGRESS.
- [ ] Random scenarios tab (default): mode select Paybill/Buy Goods, two ticks, Run 5 random; table; row → detail (shared template with Payment tab).
- [ ] tsc + ng build; headless QA with stubbed API (table, detail, no page scroll, no console errors); screenshot.
- [ ] Full suite; update handoff + PROGRESS; commit.
