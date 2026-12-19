# Angular/Tailwind UI rules

Owner's visual and interaction requirements, recorded 18 December 2026. Apply these together with AGENTS.md and MODERNIZATION_RULES.md. This is a design contract for future module work, not a claim that the current prototype already follows it.

## Visual references

- [Table/list reference](ui-reference/table.png): copied from the owner's MaestroPurchase2.png. Compact page title, filter/search toolbar, date range, New/action dropdown, records/progress indicator, large bordered table panel and a clear centered empty state.
- [Navigation/module reference](ui-reference/navigation.png): copied from the owner's menu.png. Dark compact horizontal top menu/dropdowns, current business/user context and a module hub with simple icon cards and colored top accents. **No sidebar.**
- Owner's inline confirmation example: centered white rounded card over a dimmed backdrop, amber question icon, short title/message, outlined No and orange Yes. The backdrop is visual only and must not close the dialog.

Screenshots define appearance and interaction direction. Their banking/purchasing labels, identities and example branding are not instructions to add those business features or hardcode personal information. Keep Cristore Services Management identity and the actual ported module names.

## Shell and navigation

- Use a horizontal top menu with accessible dropdowns. Use a home/module hub of compact cards for permitted modules. No left/right sidebar, including responsive/mobile variants.
- Show current tenant/business and signed-in user using trusted session data. Build menu/card visibility and action availability from centralized authorization, including the tenant Admin full-access rule.
- Keep narrow layouts usable with compact top-menu dropdowns/controlled internal overflow rather than adding a sidebar or document scroll.
- Only expose functioning implemented routes/actions. A module under construction must be absent or clearly unavailable, not a fake working link.

## No page/document scrolling

- Bound the application shell to the viewport and give each screen the actual remaining height after menus, toolbars and notices. Use a consistent flex/grid height chain, `min-h-0`, `min-w-0` and bounded panels.
- Scroll inside the current screen's table/content panel or a modal body. The whole document/page must not become the overflow path, including login, hub and narrow/short screens.
- Do not introduce oversized fixed minimum heights, responsive page-scroll escape hatches or nested viewport calculations that double-count shell height.
- Keep title/actions/filters/pager reachable. Reduce gaps/control heights or move secondary filters/details into dialogs; when needed, give a bounded internal panel its own overflow.
- Do not hide an oversized layout by setting body overflow alone. No clipped/inaccessible controls or modal footer buttons. Check short viewport, narrow viewport, zoom, long data and conditional notices in the owner's manual checklist.

## List/table pattern

1. Compact icon/title and toolbar. Provide appropriate search-field selector/search, source-supported date filters and primary New/action dropdown. Secondary filters/options belong in a compact control or popup.
2. Records indicator above the table: loaded/of total, progress/percentage, More. Reuse/adapt the salon RecordsPagerComponent. Use 15-row increments; reset paging when filters/sorting change.
3. Request server-side filtering/sorting/paging for large lists. If the endpoint has no total, show loaded count and indeterminate progress; never invent a percentage or fetch everything just to count.
4. Bordered, viewport-bounded table panel with internal vertical/horizontal scroll. Keep table headers sticky and rows compact (normally py-2). Preserve legible density, alignment and existing numeric precision.
5. Provide visible loading, no-results and safe error states. Empty state should explain filters or the available New action, as in the owner reference. No hidden data errors or silent false success.
6. Make row actions explicit and permission-aware. Confirm consequential actions with the shared confirmation dialog; cancellation must leave data unchanged.

## Owner rules added 19 December 2026

These apply to every list and dialog, existing and new:

- **Table row actions are icons, not words.** Use the shared `row-action` button with an `app-icon` (edit pencil, view eye, or an action-specific icon). Every icon button carries a `title` tooltip and an `aria-label` naming the action and the row.
- **Empty cells show `-`** (hyphen), never `—`.
- **Every modal has a closing X at the top right.** It behaves exactly like Escape: it is disabled while a save is in progress and goes through the same unsaved-changes confirmation as Cancel. Hide it only where closing is not allowed, such as a required first password change (`[closable]="false"`).
- **Number inputs have no spinner buttons and their values are left aligned.** This is set once in `styles.css` for every `input[type="number"]`; do not add `text-right` to inputs. Totals shown as table text may stay right aligned.
- **Date-range filters default to the last month:** From is the same day one month ago, To is today (`monthAgo()` and `isoDate()` from `accounts.service.ts`). Both fields set `[max]` to today so future dates are disabled, From's max is also the To date, and To's min is the From date.
- **Dialog footer order:** `Save and add another` alone on the bottom left (where the form offers it). On the right: **Save** first, then **Cancel**, and Cancel has a red background (`cancel-button`). Read-only dialogs keep a single Close. The shared Yes/No confirmation keeps the owner's outlined No and orange Yes.

## Modal forms, details and messages

- Business create/edit/detail entry happens in modals/dialogs/popups, not long inline or full-page forms. Reuse shared modal patterns rather than implementing a different overlay per module.
- **Outside/backdrop clicks never close a dialog**, including confirmations/messages. Do not copy the salon backdrop `(click)` cancellation binding.
- Provide explicit Close/Cancel. Cancel resets only the current unsaved dialog state: no inserts, updates, voids, deletes, postings or parent-state changes. Closing a payment-style dialog must not mutate the underlying workflow.
- A modal has a bounded viewport height with an internally scrolling body and reachable actions. Preserve nested-dialog stacking and reference-counted scroll locking.
- Provide accessible dialog/alertdialog semantics, labelled title/message, focus trap, sensible initial focus and focus restoration. Escape may perform an allowed nonmutating cancel when no write is in progress; handle unsaved changes deliberately. Do not use a global Enter handler that automatically confirms destructive actions regardless of focus.
- Use application MessageDialog and ConfirmDialog components for messages/confirmations. Never `window.alert`, `window.confirm` or `window.prompt`. For consequential confirmations prefer the safe default/focus and clear Yes/No or action-specific labels.
- Show validation inside the dialog; keep user-entered values after a rejected save. Disable duplicate submission while pending; show success/close only after the server confirms success. Do not silently dismiss failures.
- Outside-click protection applies to modal dialogs; ordinary navigation dropdown behavior must not accidentally close an owning form or discard its state.

## Angular engineering

- Angular and Tailwind only; do not add Bootstrap/Material component libraries unless the owner requests them.
- Prefer small standalone components, route-level lazy loading and reusable shared controls. Use reactive forms, typed request/response models, validation and clear server validation messages.
- Angular services own API access. Centralize common authentication, tenant context, request errors, 401 reauthentication and 403 access-denied behavior. Components must not make direct HTTP calls.
- Use environment/proxy configuration for the API origin. Keep HTTPS/proxy defaults working for both `ng serve` and `npm start`. Never put database credentials/connection strings in the frontend.
- A client tenant selection is a routing hint only; the server validates and binds tenant identity to the session. No browser-trusted role, user/tenant ID or permission authority.
- Preserve secure same-origin cookie/CSRF behavior. The salon project's browser token storage is not an instruction to replace this app's security model.
- All PDFs (invoices, payment receipts) and reports use the shared jsPDF renderer in `frontend/src/app/shared/pdf` (`PdfRendererService` + `PdfPreviewDialogComponent`), ported from the salon frontend (owner decision 19 December 2026). The data and every figure come from the API; the PDF is only drawn in the browser. Do not add other print paths or ad-hoc print tables.

## Owner manual UI acceptance

Provide this checklist for each relevant module; the owner records the outcome:

- Correct top menu/module cards, no sidebar and appropriate non-admin visibility; Admin sees all tenant module actions without separate grants.
- No document scroll at normal, short, narrow or zoomed sizes. Table/content/modal scrolling works internally; headers/actions remain reachable.
- Filter/search/paging/sorting, actual record counts, empty/loading/error states and long text/numeric formatting behave correctly.
- New/Edit/View open the appropriate modal. Backdrop clicks do nothing; explicit Cancel/Close has no data side effect. Focus and keyboard behavior work, including nested messages/confirmations.
- Invalid input/backend errors remain visible without losing entered data. Pending saves cannot be submitted twice.
- API rejects unauthorized actions even when the user attempts them outside visible UI controls. Tenant A cannot reach tenant B through selection, direct links, files, jobs or stale sessions.

No automated UI tests are to be added or run for these checks. Build/type-check only; owner manual acceptance is required before proceeding.
