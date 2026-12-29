# First payment year, new-customer exemption and pickup day — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Year-aware first payment on new customers, no exclusion of customers younger than 12 months, and an optional pickup day with column and filter.

**Spec:** docs/superpowers/specs/2026-12-29-first-payment-year-and-pickup-day-design.md

## Global Constraints
- Days exactly `Monday`…`Saturday`; filter value `none` = not set. Messages: "First payment year must be {Y} or {Y+1}.", "Pick a day from Monday to Saturday."
- Migration 031 additive and replay-safe; update the schema snapshot and test fixture.
- Never touch the reference projects; the pending Prettier reformat of customer-dialog.component.ts is committed together with this change (owner's working copy).

## Review Focus
1. December registration, first payment January, no year sent → next-year row only (Task 1 test).
2. May registration, first payment June → current year, desktop prepaid behaviour unchanged (existing tests).
3. Edit from an older client without PickupDay keeps the stored day (Task 2 test).
4. Customer registered 3 months ago, owing, no payment → not flagged (Task 1 test).

### Task 1: First payment year and exemption (server)
- Domain: `CustomerRules.FirstPaymentYear(DateTime accountDate, string firstPaymentMonth, int? requested) → int`.
- `CustomerInput(..., string? IdNo = null, int? FirstPaymentYear = null, string? PickupDay = null)`; `CustomerDefaults` unchanged (the form computes the year).
- `SqlCustomerStore.Create`: next-year branch as in the spec; `balance` audit object carries `year` and `startingMonth`.
- `SqlBillingStore.Candidates`: flag only when `AccountDate <= today.AddYears(-1)`.
- Tests (`FirstPaymentYearTests.cs`, host clock 15 Dec 2045): `DecemberWithJanuaryDefaultsToNextYearRow`, `ExplicitYearIsUsedAndOutOfRangeIs400`, `RecentCustomerIsNotFlagged`.

### Task 2: Pickup day (server)
- Migration 031, fixture, snapshot. `CustomerRules.PickupDays`, `NormalizePickupDay(string?) → string?`.
- `CustomerView(..., string? PickupDay = null)`; create/update save it (null on update keeps it, "" clears); list `pickupDay` filter and `pickupDay` sort.
- Tests (`PickupDayTests.cs`): `CreateEditAndClear`, `OlderClientKeepsDay`, `FilterByDayAndNotSet`, `InvalidDayIs400`, `MigrationReplays`.

### Task 3: Screens
- Customer form: Year select + "Billing starts" note (create only); Pickup day select (Not set + days).
- Customers list: Pickup day column, filter select. Type-check, build, browser check with a stubbed API.

### Task 4: PROGRESS entry, full suite, commit.
