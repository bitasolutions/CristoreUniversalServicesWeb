# M09 — M-Pesa payments and raw messages: handoff

Status: **implemented, internal tests passing; awaiting the owner's UI check** (19 December 2026).

## Source

Latest owner follow-up (21 December 2026): Payments and Raw messages are submenu screens, not tabs; Payments defaults to Unmatched only. Raw-message int/bigint flag compatibility and Unicode searching are fixed without DDL. Focused checks 15/15 and build/type-checks passed, with 0 internal databases remaining. See M14-mpesa-matching-handoff.md, Owner follow-up, for source evidence, files and owner retest steps. Earlier results below are historical.

Desktop sources (UniversalServices; identical in -lic):
- `Frm/mpesa/ProcessedMpesa`;
- `Frm/mpesa/MpesaFullMessages`;
- `Services/Repositories/MpesaService` (LoadMpesa, LoadByUser, MpesaFullMessages, SoftDeleteMessage).

Tables (read-only inspection of universal):

| Table | Rows | Details |
|---|---|---|
| `dbo.mpesa_details` | 20,580 | status 1 = matched/posted: 20,528; status 0 = unmatched: 52. Unique transaction_number. |
| `dbo.mpesa_details_deleted` | 0 | Unique transaction_number. |
| `dbo.mpesa_message` | 131,878 | Raw M-Pesa SMS. |

A matched payment is posted by CustomerService to the statement and `paidtoday`. The desktop delete does not reverse that posting.

## Owner decision (19 December 2026)

**Delete is for unmatched payments only.** A matched (posted) payment cannot be deleted from the web, so statements and M-Pesa records stay consistent.

## Behaviour

**Menu and access:**
- **M-Pesa** in the top menu and an **M-Pesa** card on Home require `mpesa.read`.
- Delete requires `mpesa.delete`.

**Payments screen** (ProcessedMpesa):
- **Filters:**
  - entry-date From/To, one month ago through today by default;
  - search on customer name (desktop), plus transaction number and tel;
  - "Unmatched only", checked by default; clear it to include matched receipts.
- **Columns:** trx number, customer, entry date, trx date, trx time, tel, amount, and a Matched/Unmatched badge.
- **Paging:** server-side, 15 at a time with More, newest first. The total amount for the filter is shown.
- **Excel:**
  - downloads an .xlsx of the whole filter, with a bold, frozen header, real dates and 0.00 amounts;
  - capped at 50,000 rows (narrow the filter beyond that);
  - built with no third-party library.
- **Delete** (a red icon, unmatched rows only):
  - opens a popup with the payment details and a required reason;
  - copies the row to `mpesa_details_deleted` (DeletedBy = username, DeleteDate in Nairobi time, DeletedIdvoucherMpesa) and removes it, in one transaction;
  - keeps the full message text (the desktop stored an empty one);
  - deletes by id, not by trimmed transaction number;
  - is audited as `MpesaPaymentDeleted`, with the reason and the row.
  - A transaction already recorded as deleted gets a 409 and nothing moves.
- **Not ported:** Print (the desktop report). Excel covers the export.

**Raw messages screen** (MpesaFullMessages):
- filter by day (today by default) and/or text; clear the day to search all days;
- columns: received date/time, message, used;
- server-side paging.

## Endpoints

| Method | Path | Policy |
|---|---|---|
| GET | /api/mpesa/payments?from=&to=&search=&unmatched=&skip=&take= | mpesa.read |
| GET | /api/mpesa/payments/export?from=&to=&search=&unmatched= (.xlsx) | mpesa.read |
| POST | /api/mpesa/payments/{id}/delete `{ reason }` (204 / 400 matched / 404 / 409) | mpesa.delete |
| GET | /api/mpesa/messages?day=&search=&skip=&take= | mpesa.read |

## Migration

`database/universal/010_mpesa_access.sql` (additive, replay-safe) grants to app_runtime:

| Table | Grants |
|---|---|
| mpesa_details | SELECT, DELETE |
| mpesa_details_deleted | SELECT, INSERT |
| mpesa_message | SELECT |

No UPDATE is granted on these tables, and there is no schema or data change. The Development API applies it on startup.

## Verification

- Backend: `MpesaTests`, 4 tests:
  - filters, paging, totals and an Excel content check;
  - delete rules (reason, matched refused, 404, the move with fields and audit, an already-deleted transaction gets 409 with nothing moved);
  - raw messages by day and text;
  - permissions and the runtime having no UPDATE/DELETE beyond its grants.
- Full suite **87/87 passed** on isolated databases.
- Angular production build: clean.

## Owner UI checklist

| # | Check | Result |
|---|---|---|
| 1 | The M-Pesa menu and card show; Payments opens on today's date | Pending |
| 2 | Pick a date range with payments: the total, Unmatched only and search work | Pending |
| 3 | Excel opens in Excel with the same rows as the filter | Pending |
| 4 | Matched rows have no delete; an unmatched row deletes only with a reason and leaves the list | Pending |
| 5 | Raw messages: today's messages; clearing the day and typing text searches all days | Pending |
