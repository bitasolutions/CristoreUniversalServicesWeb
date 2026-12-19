# M10 — M-Pesa API settings: handoff

Status: **implemented, internal tests passing; awaiting the owner's UI check** (19 December 2026).

## Source

Desktop `Frm/Config/MpesaApiSettings` and `Models/PortalMpesaApiConfig`, saving to `dbo.tblMpesaApiAuth`. The primary UniversalServices and UniversalServices-lic copies are byte-identical (see the M06–M10 plan), so the primary copy was used.

Table, as inspected read-only in universal: Id identity PK, [Key] varchar(150), Secret varchar(150), Shortcode varchar(50), HoCode varchar(50), Initiator varchar(50), [Security] varchar(max), Uploaded int NOT NULL default 0, BaseUrl varchar(100) NOT NULL with a desktop default address. It has 0 rows in universal.

## Behaviour

- **Screen:** a fourth card, **M-Pesa API**, on Settings, with Edit/Create (`settings.write`) opening a modal.
- **Card display:** till no, head-office code, portal initiator, base URL, and "Saved / Not set" for the key, secret and initiator password.
- **Required, in desktop order:**
  - consumer key;
  - consumer secret;
  - till no;
  - head-office code;
  - portal initiator;
  - initiator password.
- **Optional:** the base URL. It must be a full http(s) address if given.
- **Secrets are write-only:**
  - The key, secret and initiator password are never returned to the browser or written to the audit.
  - An empty box keeps the stored value.
  - A secret is required only while nothing is stored.
  - The initiator password is stored exactly as typed (not trimmed), like the desktop.
- **Base URL:**
  - Empty on create: the database default applies.
  - Empty on update: the stored address is kept.
- **Uploaded:** 0 on create and 1 on update, as the desktop sets it.
- **Single row and stale check:**
  - The row is locked for the save.
  - An outdated version gets a 409 with "Load latest values".
  - Creating when a row already exists also gets a 409.
- **Audit:** `MpesaApiSettingsCreated` / `MpesaApiSettingsUpdated`, with before/after without secrets and keyChanged/secretChanged/securityChanged flags.
- **Not ported:** the desktop's follow-up password push to the external portal. It builds its URL from the row object, so it never reached a valid address. The web makes no external call.

## Endpoints

| Method | Path | Policy |
|---|---|---|
| GET | /api/settings/mpesa-api (204 when no row) | settings.read |
| PUT | /api/settings/mpesa-api `{ version, changes }` | settings.write |

## Migration

`database/universal/008_mpesa_api_settings_access.sql` (additive, replay-safe) grants SELECT, INSERT and UPDATE on dbo.tblMpesaApiAuth to app_runtime. It makes no table, column or data change and grants no DELETE. The Development API applies it on startup.

## Also in this change: SMS modem fields hidden (owner, 19 December 2026)

- The SMS settings dialog and card no longer show COM port, baud or GSM timeout.
- The stored values are kept: the dialog still sends them back unchanged, for the desktop.

## Verification

- Backend:
  - new test `SettingsTests.MpesaApiSettingsFollowDesktopRulesWithWriteOnlySecrets`;
  - a 403 check for ordinary users;
  - a runtime-role no-DELETE check.
- Full suite **78/78 passed** on isolated databases.
- Angular production build: clean.

## Owner UI checklist

| # | Check | Result |
|---|---|---|
| 1 | Settings shows four cards; SMS has no modem row | Pending |
| 2 | SMS edit dialog has no COM port/baud/timeout; saving keeps the desktop modem values | Pending |
| 3 | M-Pesa API Create: Save with empty boxes lists the first missing field (desktop order) | Pending |
| 4 | After create, the card shows Saved for key/secret/password; secrets never appear | Pending |
| 5 | Edit with secret boxes empty keeps them; typing a new one replaces it | Pending |
| 6 | Two tabs: saving in one makes the other get "changed since" with Load latest values | Pending |
