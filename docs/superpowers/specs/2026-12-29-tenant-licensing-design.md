# Tenant licensing (SaaS) — design

Owner request, 29 Dec 2026: "Licensing — it's a SaaS and the licence belongs to a tenant. Charges also belong to a tenant,
not uniform. No packages either. Show a licence banner when a user logs in. Expired: lock modules. Add a way for peter to
reactivate a tenant from the tenant panel." Owner chose **read-only** for an expired company.

## Goals
- One licence per company: end date, charge (KES) and billing period in months, set per company. No packages or price list.
- Expired (end date before today, EAT) = view only: the server refuses every change for that company.
- Banner on every screen after sign-in: amber (5 days or fewer left), red (expired, view only). Owner 29 Dec 2026: nothing is shown while more than 5 days are left (the grey "active" bar was removed).
- Peter renews/reactivates from Platform › Companies, with a renewal history.

## Non-goals / anti-goals
- No payment collection for licences, no invoices to tenants, no packages or feature tiers.
- Must not lose customer money: M-Pesa callbacks and pulls keep storing payments while expired.
- Must not lock existing companies on deploy: no licence set = active until peter sets one. **Superseded 29 Dec 2026 (owner):** a company without a licence gets the default — one day at KES 1,500, period 1 month (master migration 0004 for existing companies; new companies created without one). 0004 is applied by hand, so live companies are only affected when the owner runs it.
- Company admins must not be able to change their own licence (it lives in the control database only).

## Approaches considered
1. **Control database (`platform.Tenants`) + history table** — chosen. Tenants cannot reach it; peter's panel already writes there.
2. Desktop `tbllicense` in each company database — rejected: the company's own admin/database can alter it.
3. Signed licence keys — rejected: needless for a single-host SaaS where the server owns the registry.

## Decisions
- Master migration `0003_tenant_licences.sql` (additive): new `platform.TenantLicences` (one row per company: end date,
  charge, period) and `platform.TenantLicenceHistory`. Reader role: SELECT only. Built as its own table, not columns on
  `platform.Tenants`: sessions are bound to that row's version, so a renewal there signed every user out (found in tests).
- States: NotSet (no end date), Active, EndsSoon (≤ 5 days left, as the desktop warned), Expired (end date < today EAT).
  The end date is the last usable day.
- Server gate: authenticated non-GET `/api` requests of an expired company get 403 "Licence expired on d MMM yyyy. View
  only — contact Cristore to renew." Allowed while expired: `/api/auth/*`, `/api/platform/*` (peter), import "check",
  bulk-match preview, reminder preview, stopping a reminder batch. Payment links (anonymous) are untouched.
- Background while expired: payment intake and M-Pesa pull continue (stored); automatic matching, receipts/thank-you SMS,
  SMS reminder batches and monthly reminders pause and resume after renewal.
- Renewal writes through the Provisioning connection (the app's master login may be read-only), records history with
  peter's username; "Extend by one period" = from the current end date if not yet expired, otherwise from today.
- Create company accepts optional first licence (UI asks for it).
- Before 0003 is applied to a database, the missing table reads as NotSet (no outage); deployment docs list 0003.
- Builder's call: change buttons are not greyed out one by one (dozens of screens); the red banner says view only and any
  save shows the server's expiry message. Payment links (`/api/pay`) are exempt from the gate even with a cookie.

## Left to the builder
Exact layout of the banner and the licence dialog, following docs/UI_RULES.md (modal, no outside-click dismissal).
