# Module sequence and acceptance gates

> Updated owner workflow (18 December 2026): internal backend tests are authorized on isolated databases. Continue verified backend foundation parts; stop for the owner at the UI handoff. Older manual-only gates below are historical where they conflict. See PROGRESS.md and docs/modules/M01.2-backend-plan.md.


Current owner model: port the existing WinForms application and schema, one module/part at a time. This sequence is a recommendation, not authorization to implement every phase in one turn. The owner chooses the active part and manually accepts it before the next begins.

## Current checkpoint

M01.1 routing and M01.2/M01.3 tenant-bound login/Admin backend are implemented and internally verified; see PROGRESS.md for measured results. Tenant role migration remains pending for deployed databases. M02.1 tenant-code login/session integration, shared shell and dialogs are now implemented and compiled; owner manual testing is the current gate (modules/M02.1-ui-handoff.md). Canonical legacy business modules remain later parts. The owner resumes manual testing at this UI boundary.

| Part | Scope | Completion gate |
|---|---|---|
| M00 — alignment | Shared Codex/Claude rules, reference map, baseline/gap inventory | Documentation records owner decisions without changing implementation/data |
| M01 — tenant/auth/permission foundation | Inspect current WinForms identity and salon contracts; plan then implement shared-URL tenant resolution, separate tenant DB routing, secure web identity adaptation and tenant Admin bypass | Builds/type checks and owner manual login/disablement/Admin/non-admin/cross-tenant/session checks; additive master/tenant migrations reviewed/applied only as requested |
| M02 — shared UI shell | Top navigation/module hub, reusable modal/message/confirmation controls, internal-scroll viewport and table/pager patterns | Owner manually accepts screenshots/layout, no sidebar/body scroll, no outside-dismissal, keyboard/cancel/loading/errors |
| M03 — estates port | Trace and port existing estate model/repository/form behavior using canonical estate tables and minimal changes | Owner manually accepts create/read/edit/validation/permissions and desktop-compatible persisted data |
| M04 — customers port | Trace and port customer registration/search/details, source counters/references/estate links and existing validation | Owner manually accepts the complete customer workflow, including cancel/error behavior and existing identifiers; no unreviewed financial side effects |
| M05 — opening balances | Trace actual opening/statement behavior and reconciliation evidence, preserve historical records, add required audit through migrations | Owner manually accepts approved debit/credit/zero/date/correction examples; no synthetic prototype semantics substituted for source rules |
| M06 onward — business modules | Billing cycles, invoices/deliveries, payments/reconciliation, expenses, reports, communications in individually agreed parts | Finish and owner-test each module before beginning another; financial rules and provider contracts must be understood before activation |

M01 and M02 must themselves be split into bounded, reviewable parts where needed; do not implement the entire multi-tenant foundation/UI in one uncontrolled batch. Master registry schema, login contract, tenant session binding, authorization and worker isolation are explicit boundaries to inspect and plan.

For every part: source trace → small port plan → implement/reuse → build/type-check → document migrations/manual steps → **Ready for owner manual testing** → fix reported issues → **Owner accepted** → next requested part. No automated tests; no destructive schema operations or automatic cleanup of earlier prototype objects.

## Current implementation gaps to address in the appropriate part

- Registry/resolver/factory infrastructure exists, but catalog setup and owner manual routing checks are pending. Current HTTP authentication/business endpoints still use a single configured connection until M01.2 safely binds tenant sessions.
- Current permission policies require permission claims; a trusted Admin role bypass has not yet been implemented.
- Current customer/estate/opening persistence uses the earlier parallel app prototype tables. Each actual module needs explicit mapping back to the existing desktop implementation/schema.
- M02.1 now supplies the login/top menu/module hub and shared dialog/viewport foundation; owner manual acceptance is pending. Business lists and modal forms await their individual ports. The old prototype is retained without an active route.
- Focused backend tests are now authorized and use fresh isolated internal databases. Browser/UI testing and owner acceptance are separate.
- Existing app schema additions in universal remain present. Do not drop them or treat them as automatic canonical replacements. No financial migration/posting or external dispatch is authorized by this sequence.


