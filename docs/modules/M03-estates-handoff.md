# M03 — Estates handoff

Status: **Ready for owner manual UI testing.** Backend internally verified. No owner result recorded yet. Scope, source trace and owner decisions are in M03-estates-plan.md.

## What changed

- **API on canonical dbo.estate** (replaces the prototype that wrote app.Estates; that table and its rows are untouched):
  - `GET /api/estates` and `GET /api/estates/{id}` require `estates.read`.
  - `POST /api/estates` and `PUT /api/estates/{id}` require `estates.write` and CSRF.
  - Admin needs no grants. There is no delete endpoint, matching the desktop.
- **Validation** follows the desktop order:
  - name required; code required;
  - code ≤ 5 and name ≤ 255 characters;
  - printable ASCII only (the columns are varchar);
  - charges > 0 with 2 decimals;
  - Start No ≥ 1;
  - code unique and name unique, case-insensitive.
  - Code and name are trimmed and saved in capitals, as in the desktop.
- **Desktop defects corrected:**
  - editing with an unchanged code no longer fails "not unique";
  - over-long codes and duplicate names give clear messages, not SQL errors;
  - a stale edit returns 409 instead of rewinding Start No (customer numbering).
  - Start No remains fully editable (owner decision).
- **Audit:** `EstateCreated` / `EstateUpdated` with before/after values, written in the same transaction.
- **Tenant migration** `database/universal/004_estate_runtime_access.sql`: grants SELECT/INSERT/UPDATE on dbo.estate to app_runtime (no DELETE). There are no schema changes. It is guarded and skips a tenant without dbo.estate. Development API startup applies it automatically.
- **UI:**
  - The Home "Estates" card is now active, and an Estates link appears in the top menu.
  - The list screen has search by code or name, Refresh, New estate, the records pager (15-row More), and a sticky-header table that scrolls internally.
  - Edit (or View without write access) opens from the button or by double-click.
  - The modal has Save, "Save and add another" and Cancel. Cancel asks before discarding unsaved entries. The backdrop does nothing.
  - On 409 it offers "Load latest values".
- `ApiError` now carries the server's own 400/409 message, so validation text appears inside the form.
- The unrouted prototype screen now has a local copy of its retired type, so it still compiles.

## Internal verification (18 December 2026)

- **Backend suite:** 61 passed, 0 failed, 0 skipped, on new isolated SQL Server 2014 databases, using a synthetic copy of the canonical dbo.estate definition. 4 new EstateTests cover:
  - create, upper-case normalization, and edit with an unchanged code;
  - the audit before/after record, and 404 for an unknown estate;
  - all validation messages;
  - a stale-numbering 409 that leaves the database unchanged;
  - an ordinary user needing each grant;
  - the runtime role being able to read and update but not delete.
- **Updated tests:**
  - Two migration tests had a hard-coded tenant script count of 3. It is now derived from the embedded scripts.
  - The prototype customer tests now seed their app.Estates row directly.
- **Builds:** solution build 0 warnings / 0 errors. Angular `ngc --noEmit` passed. The production build succeeded with no warnings (initial 372.27 kB, estates lazy chunk 16.74 kB), in a temporary output folder.
- **Not done:** no browser/UI automation, no deployed database writes, and no process restarts.

## Start for testing

Done: the owner-approved restart stopped PID 28300 and started the new API (PID 18492), which applied 004 to tenant-a and tenant-b. To restart again later:

```powershell
dotnet run --project src/CristoreServicesManagement.Api --launch-profile https
```

The frontend dev server picks up source changes. If it isn't running: `cd frontend; npm start`, then open https://localhost:4200.

Testing uses real data: tenant-a (universal) has 26 live estates used by 2,101 customers. Edits there are real and audited. Prefer creating a test estate, or use tenant-b (Test) for experiments. Changing an estate's Start No changes the next customer house code that the desktop issues.

## Owner manual checklist

| Check | Expected result | Owner result |
|---|---|---|
| Home as Admin / user with estates.read / user without | Estates card active (or "Not yet available"); top-menu Estates link only with read access | Pending |
| Open Estates | Real estates sorted by code; Numbering and Charges right-aligned, 2 decimals; records "15 of N" with More | Pending |
| Search "ab" / estate name part / nonsense | Case-insensitive code-or-name filter; "No estates match" message; pager resets | Pending |
| New estate → valid entries → Save | Saved in capitals; dialog closes; row appears | Pending |
| New → Save and add another | Saves, form clears to a new estate, focus on code | Pending |
| Empty name/code, code > 5, charges 0 or 1.234, Start No 0 | Inline field errors; nothing saved; entries kept | Pending |
| Duplicate code or name (different case) | "Estate code/name is not unique." inside the dialog | Pending |
| Edit an estate, change only charges, Save | Succeeds (desktop always failed here) | Pending |
| Stale edit: open an estate, change its Start No in another tab/desktop, save the first | Conflict message + "Load latest values"; database keeps the newer value | Pending |
| Cancel with/without changes; Escape; backdrop click | No save; discard confirmation only when changed; backdrop does nothing | Pending |
| User with estates.read only | View button; read-only fields; Close only; direct API write is 403 | Pending |
| Narrow 360px, short 500px, 200% zoom, long names | No page scroll; table/dialog scroll internally; buttons reachable; long names truncate with tooltip | Pending |
| tenant-b | Shows only tenant-b's estates | Pending |
| Desktop app after web edits | Desktop list shows the same values; new customers use the new charges/numbering | Pending |

## Known limits

- The list loads all estates (a small reference table, matching the desktop) and filters in the browser.
- The desktop company-details form (Frm/Estate/CompanyDetail) is not part of this module.
- The prototype customer/opening-balance endpoints still use app.Estates until M04/M05.
- Reloading the browser returns to Home (existing shell behavior).
